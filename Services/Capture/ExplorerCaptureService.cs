using System.Collections;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using DeskFreeze.Models;

namespace DeskFreeze.Services.Capture;

public sealed class ExplorerCaptureService
{
    private static readonly Guid KnownFolderDownloadsId = new("374DE290-123F-4565-9164-39C4925E467B");

    private static readonly Dictionary<string, Func<string?>> KnownShellClsidResolvers =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["{00021400-0000-0000-C000-000000000046}"] = () => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            ["{B4BFCC3A-DB2C-424C-B029-7FE99A87C641}"] = () => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            ["{374DE290-123F-4565-9164-39C4925E467B}"] = () => NativeWindowInterop.TryGetKnownFolderPath(KnownFolderDownloadsId),
            ["{088E3905-0323-4B02-9826-5D99428E115F}"] = () => NativeWindowInterop.TryGetKnownFolderPath(KnownFolderDownloadsId),
            ["{FDD39AD0-238F-46AF-ADB4-6C85480369C7}"] = () => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            ["{D3162B92-9365-467A-956B-92703A50AE5E}"] = () => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            ["{450D8FBA-AD25-11D0-98A8-0800361B1103}"] = () => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            ["{33E28130-4E1E-4676-835A-98395C3BC3BB}"] = () => Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            ["{24AD3AD4-A569-4530-98E1-AB02F9417AA8}"] = () => Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            ["{4BD8D571-6D19-48D3-BE97-422220080E43}"] = () => Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            ["{3DFDF296-DBEC-4FB4-81D1-6A3438BCF4DE}"] = () => Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            ["{18989B1D-99B5-455B-841C-AB7C74E4DDFC}"] = () => Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            ["{F86FA3AB-70D2-4FC7-9C99-FCBF05467F3A}"] = () => Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)
        };

    private static readonly Dictionary<string, Func<string?>> KnownFolderNameResolvers =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["Desktop"] = () => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            ["Masaüstü"] = () => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            ["Downloads"] = () => NativeWindowInterop.TryGetKnownFolderPath(KnownFolderDownloadsId),
            ["İndirilenler"] = () => NativeWindowInterop.TryGetKnownFolderPath(KnownFolderDownloadsId),
            ["Documents"] = () => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            ["Belgeler"] = () => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            ["Pictures"] = () => Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            ["Resimler"] = () => Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            ["Music"] = () => Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            ["Müzikler"] = () => Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            ["Videos"] = () => Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            ["Videolar"] = () => Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)
        };

    private readonly Action<string, Exception> _errorLogger;

    public ExplorerCaptureService(Action<string, Exception>? errorLogger = null)
    {
        _errorLogger = errorLogger ?? Program.LogError;
    }

    public List<FolderWindowState> CaptureOpenFolders(IReadOnlyDictionary<IntPtr, int>? zOrderMap = null)
    {
        var folders = new List<FolderWindowState>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var capturedHwnds = new HashSet<IntPtr>();

        // 1. Katman: Shell.Application.Windows() (Document.Folder.Self.Path öncelikli — Türkçe karakter güvenli)
        CaptureFromShellCom(capturedHwnds, seenPaths, folders, zOrderMap);

        // 2. & 3. Katman: Win32 CabinetWClass -> ToolbarWindow32 -> UIA / Pencere başlığı fallback
        CaptureFromCabinetWClass(capturedHwnds, seenPaths, folders, zOrderMap);

        return folders;
    }

    public static Dictionary<IntPtr, string> EnumerateOpenExplorerHandles()
    {
        var handles = new Dictionary<IntPtr, string>();
        object? shell = null;
        object? windows = null;

        try
        {
            var shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType is null)
            {
                return handles;
            }

            shell = Activator.CreateInstance(shellType);
            if (shell is null)
            {
                return handles;
            }

            windows = shellType.InvokeMember("Windows", BindingFlags.InvokeMethod, null, shell, null);
            if (windows is not IEnumerable enumerable)
            {
                return handles;
            }

            foreach (var window in enumerable)
            {
                if (window is null)
                {
                    continue;
                }

                try
                {
                    var hwnd = TryExtractHwnd(window);
                    var path = TryExtractFolderPath(window);
                    if (hwnd != IntPtr.Zero && !string.IsNullOrWhiteSpace(path))
                    {
                        handles[hwnd] = path;
                    }
                }
                catch
                {
                    // Yoksay.
                }
                finally
                {
                    ReleaseCom(window);
                }
            }
        }
        catch
        {
            // Yoksay.
        }
        finally
        {
            ReleaseCom(windows);
            ReleaseCom(shell);
        }

        return handles;
    }

    private void CaptureFromShellCom(
        HashSet<IntPtr> capturedHwnds,
        HashSet<string> seenPaths,
        List<FolderWindowState> folders,
        IReadOnlyDictionary<IntPtr, int>? zOrderMap)
    {
        object? shell = null;
        object? windows = null;

        try
        {
            var shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType is null)
            {
                return;
            }

            shell = Activator.CreateInstance(shellType);
            if (shell is null)
            {
                return;
            }

            windows = shellType.InvokeMember("Windows", BindingFlags.InvokeMethod, null, shell, null);
            if (windows is not IEnumerable enumerable)
            {
                return;
            }

            foreach (var window in enumerable)
            {
                if (window is null)
                {
                    continue;
                }

                try
                {
                    var path = TryExtractFolderPath(window);
                    if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path) || !seenPaths.Add(path))
                    {
                        continue;
                    }

                    var hwnd = TryExtractHwnd(window);
                    if (hwnd != IntPtr.Zero)
                    {
                        capturedHwnds.Add(hwnd);
                    }

                    folders.Add(BuildFolderWindowState(path, hwnd, zOrderMap));
                }
                catch (Exception ex)
                {
                    _errorLogger("ExplorerCaptureService.ShellComItem", ex);
                }
                finally
                {
                    ReleaseCom(window);
                }
            }
        }
        catch (Exception ex)
        {
            _errorLogger("ExplorerCaptureService.CaptureFromShellCom", ex);
        }
        finally
        {
            ReleaseCom(windows);
            ReleaseCom(shell);
        }
    }

    private void CaptureFromCabinetWClass(
        HashSet<IntPtr> capturedHwnds,
        HashSet<string> seenPaths,
        List<FolderWindowState> folders,
        IReadOnlyDictionary<IntPtr, int>? zOrderMap)
    {
        try
        {
            NativeWindowInterop.EnumWindows((hWnd, lParam) =>
            {
                if (capturedHwnds.Contains(hWnd) ||
                    !NativeWindowInterop.IsWindowVisible(hWnd) ||
                    NativeWindowInterop.IsCloaked(hWnd))
                {
                    return true;
                }

                if (!NativeWindowInterop.GetWindowClassName(hWnd).Equals("CabinetWClass", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                // 2. Katman: Hızlı Win32 ToolbarWindow32 ("Adres: ..." / "Address: ...")
                var resolvedPath = TryReadAddressFromToolbarChild(hWnd);

                // 3. Katman: UIA adres çubuğu veya pencere başlığı
                if (string.IsNullOrWhiteSpace(resolvedPath))
                {
                    resolvedPath = TryReadExplorerAddressViaUia(hWnd);
                }

                if (string.IsNullOrWhiteSpace(resolvedPath))
                {
                    var title = NativeWindowInterop.GetTitle(hWnd);
                    var cleanedTitle = CleanExplorerWindowTitle(title);
                    resolvedPath = ResolveKnownFolderPath(null, null, cleanedTitle);
                    if (string.IsNullOrWhiteSpace(resolvedPath) && Directory.Exists(cleanedTitle))
                    {
                        resolvedPath = cleanedTitle;
                    }
                }

                if (!string.IsNullOrWhiteSpace(resolvedPath) &&
                    Directory.Exists(resolvedPath) &&
                    seenPaths.Add(resolvedPath))
                {
                    capturedHwnds.Add(hWnd);
                    folders.Add(BuildFolderWindowState(resolvedPath, hWnd, zOrderMap));
                }

                return true;
            }, IntPtr.Zero);
        }
        catch (Exception ex)
        {
            _errorLogger("ExplorerCaptureService.CaptureFromCabinetWClass", ex);
        }
    }

    private static string? TryReadAddressFromToolbarChild(IntPtr cabinetHwnd)
    {
        string? found = null;
        NativeWindowInterop.EnumChildWindows(cabinetHwnd, (childHwnd, lParam) =>
        {
            var cls = NativeWindowInterop.GetWindowClassName(childHwnd);
            if (!cls.Equals("ToolbarWindow32", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var text = NativeWindowInterop.GetTitle(childHwnd);
            var candidate = ExtractAddressText(text);
            if (string.IsNullOrWhiteSpace(candidate))
            {
                return true;
            }

            if (Directory.Exists(candidate))
            {
                found = candidate;
                return false;
            }

            var resolved = ResolveKnownFolderPath(null, null, candidate);
            if (!string.IsNullOrWhiteSpace(resolved) && Directory.Exists(resolved))
            {
                found = resolved;
                return false;
            }

            return true;
        }, IntPtr.Zero);

        return found;
    }

    internal static string? ExtractAddressText(string? rawToolbarText)
    {
        if (string.IsNullOrWhiteSpace(rawToolbarText))
        {
            return null;
        }

        var trimmed = rawToolbarText.Trim();
        if (trimmed.StartsWith("Address:", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed["Address:".Length..].Trim();
        }

        if (trimmed.StartsWith("Adres:", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed["Adres:".Length..].Trim();
        }

        return null;
    }

    private static string? TryReadExplorerAddressViaUia(IntPtr hWnd)
    {
        try
        {
            var task = Task.Run(() =>
            {
                var root = AutomationElement.FromHandle(hWnd);
                if (root is null)
                {
                    return null;
                }

                var toolbarCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ToolBar);
                var toolbars = root.FindAll(TreeScope.Descendants, toolbarCond);
                foreach (AutomationElement tb in toolbars)
                {
                    var candidate = ExtractAddressText(tb.Current.Name);
                    if (string.IsNullOrWhiteSpace(candidate))
                    {
                        continue;
                    }

                    if (Directory.Exists(candidate))
                    {
                        return candidate;
                    }

                    var resolved = ResolveKnownFolderPath(null, null, candidate);
                    if (!string.IsNullOrWhiteSpace(resolved) && Directory.Exists(resolved))
                    {
                        return resolved;
                    }
                }

                return null;
            });

            return task.Wait(300) ? task.Result : null;
        }
        catch
        {
            return null;
        }
    }

    internal static string? ResolveKnownFolderPath(string? locationUrl, string? selfPath, string? locationName)
    {
        // 1. Önce doğrudan Unicode Self.Path kontrol et (Shell COM LocationURL Türkçe karakterleri ANSI %F6 olarak bozabilir!)
        if (!string.IsNullOrWhiteSpace(selfPath))
        {
            var trimmedSelf = selfPath.Trim();
            if (!trimmedSelf.StartsWith("::", StringComparison.Ordinal) &&
                !trimmedSelf.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
            {
                return trimmedSelf;
            }

            foreach (var (clsid, resolver) in KnownShellClsidResolvers)
            {
                if (trimmedSelf.Contains(clsid, StringComparison.OrdinalIgnoreCase))
                {
                    var resolved = resolver();
                    if (!string.IsNullOrWhiteSpace(resolved))
                    {
                        return resolved;
                    }
                }
            }
        }

        // 2. file:// LocationURL yalnızca geçerli ve bozulmamış bir yol veriyorsa kullan
        if (!string.IsNullOrWhiteSpace(locationUrl) &&
            Uri.TryCreate(locationUrl, UriKind.Absolute, out var uri) &&
            uri.IsFile &&
            !string.IsNullOrWhiteSpace(uri.LocalPath) &&
            !uri.LocalPath.Contains('\uFFFD'))
        {
            return uri.LocalPath;
        }

        // 3. Bilinen klasör adı (Masaüstü, Belgeler, İndirilenler vb.)
        if (!string.IsNullOrWhiteSpace(locationName) &&
            KnownFolderNameResolvers.TryGetValue(locationName.Trim(), out var nameResolver))
        {
            var resolved = nameResolver();
            if (!string.IsNullOrWhiteSpace(resolved))
            {
                return resolved;
            }
        }

        return null;
    }

    internal static string CleanExplorerWindowTitle(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return string.Empty;
        }

        var cleaned = title.Trim();
        string[] suffixes = [" - Dosya Gezgini", " - File Explorer"];
        foreach (var suffix in suffixes)
        {
            if (cleaned.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && cleaned.Length > suffix.Length)
            {
                cleaned = cleaned[..^suffix.Length].Trim();
            }
        }

        var trTabsIdx = cleaned.IndexOf(" ve ", StringComparison.OrdinalIgnoreCase);
        if (trTabsIdx > 0 && cleaned.Contains("sekme", StringComparison.OrdinalIgnoreCase))
        {
            cleaned = cleaned[..trTabsIdx].Trim();
        }

        var enTabsIdx = cleaned.IndexOf(" and ", StringComparison.OrdinalIgnoreCase);
        if (enTabsIdx > 0 && cleaned.Contains("more tab", StringComparison.OrdinalIgnoreCase))
        {
            cleaned = cleaned[..enTabsIdx].Trim();
        }

        return cleaned;
    }

    private static FolderWindowState BuildFolderWindowState(string path, IntPtr hwnd, IReadOnlyDictionary<IntPtr, int>? zOrderMap = null)
    {
        var folderState = new FolderWindowState
        {
            Path = path,
            ZOrder = hwnd != IntPtr.Zero && zOrderMap is not null && zOrderMap.TryGetValue(hwnd, out var z) ? z : null
        };
        if (hwnd != IntPtr.Zero &&
            NativeWindowInterop.TryGetWindowGeometry(
                hwnd,
                out var x,
                out var y,
                out var width,
                out var height,
                out var state))
        {
            folderState.X = x;
            folderState.Y = y;
            folderState.Width = width;
            folderState.Height = height;
            folderState.WindowState = state;
        }

        return folderState;
    }

    private static IntPtr TryExtractHwnd(object window)
    {
        try
        {
            var raw = window.GetType().InvokeMember("HWND", BindingFlags.GetProperty, null, window, null);
            return raw is null ? IntPtr.Zero : new IntPtr(Convert.ToInt64(raw));
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    private static string? TryExtractFolderPath(object window)
    {
        var windowType = window.GetType();
        string? locationUrl = null;
        string? locationName = null;
        string? selfPath = null;

        try
        {
            locationUrl = windowType.InvokeMember("LocationURL", BindingFlags.GetProperty, null, window, null) as string;
        }
        catch (COMException)
        {
            return null;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is COMException)
        {
            return null;
        }

        try
        {
            locationName = windowType.InvokeMember("LocationName", BindingFlags.GetProperty, null, window, null) as string;
        }
        catch
        {
            // Yoksay.
        }

        object? document = null;
        object? folder = null;
        object? self = null;
        try
        {
            document = windowType.InvokeMember("Document", BindingFlags.GetProperty, null, window, null);
            if (document is not null)
            {
                folder = document.GetType().InvokeMember("Folder", BindingFlags.GetProperty, null, document, null);
                if (folder is not null)
                {
                    self = folder.GetType().InvokeMember("Self", BindingFlags.GetProperty, null, folder, null);
                    if (self is not null)
                    {
                        selfPath = self.GetType().InvokeMember("Path", BindingFlags.GetProperty, null, self, null) as string;
                    }
                }
            }
        }
        catch
        {
            // Yoksay.
        }
        finally
        {
            ReleaseCom(self);
            ReleaseCom(folder);
            ReleaseCom(document);
        }

        return ResolveKnownFolderPath(locationUrl, selfPath, locationName);
    }

    private static void ReleaseCom(object? comObject)
    {
        if (comObject is not null && Marshal.IsComObject(comObject))
        {
            try
            {
                Marshal.ReleaseComObject(comObject);
            }
            catch
            {
                // Yoksay.
            }
        }
    }
}
