using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DeskFreeze.Services;
using WpfKey = System.Windows.Input.Key;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace DeskFreeze.UI;

public sealed class HotkeyDialog : Window
{
    private static readonly HashSet<string> CommonSystemHotkeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "Ctrl+Q", "Ctrl+W", "Ctrl+C", "Ctrl+V", "Ctrl+X", "Ctrl+Z", "Ctrl+Y",
        "Ctrl+A", "Ctrl+S", "Ctrl+F", "Ctrl+G", "Ctrl+P", "Ctrl+N", "Ctrl+T",
        "Ctrl+R", "Alt+F4"
    };

    private static readonly System.Windows.Media.SolidColorBrush AmberWarningDark = CreateFrozenBrush(0xFB, 0xBF, 0x24);
    private static readonly System.Windows.Media.SolidColorBrush AmberWarningLight = CreateFrozenBrush(0xB4, 0x53, 0x09);

    private readonly Func<string, string?> _conflictChecker;
    private readonly bool _allowShift;
    private readonly TextBlock _previewText;
    private readonly TextBlock _statusText;
    private readonly System.Windows.Controls.Button _saveButton;
    private string? _capturedHotkey;

    public string? SelectedHotkey { get; private set; }
    public bool WasCleared { get; private set; }

    public HotkeyDialog(
        string title,
        string subtitle,
        string? currentHotkey,
        bool allowClear,
        Func<string, string?> conflictChecker,
        bool allowShift = true)
    {
        _conflictChecker = conflictChecker;
        _allowShift = allowShift;
        _capturedHotkey = currentHotkey;

        Title = title;
        Width = 460;
        Height = 290;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WpfTheme.ApplyWindowChrome(this);

        var root = new Grid { Margin = new Thickness(22) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var headerBlock = new TextBlock
        {
            Text = title,
            FontSize = 17,
            FontWeight = FontWeights.SemiBold,
            Foreground = WpfTheme.TextPrimary
        };

        var subBlock = new TextBlock
        {
            Text = subtitle,
            FontSize = 12.5,
            Foreground = WpfTheme.TextSecondary,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 14)
        };

        _previewText = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(currentHotkey) ? "Tuş kombinasyonuna basın..." : currentHotkey,
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            Foreground = string.IsNullOrWhiteSpace(currentHotkey) ? WpfTheme.TextSecondary : WpfTheme.Accent,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        var captureCard = new Border
        {
            Background = WpfTheme.BgCard,
            BorderBrush = WpfTheme.Accent,
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(10),
            Height = 64,
            Child = _previewText
        };

        _statusText = new TextBlock
        {
            Text = allowShift
                ? "Örnek: Ctrl+Alt+Shift+D, Ctrl+Alt+1, Ctrl+Shift+F9"
                : "Örnek: Ctrl+Alt+1, Ctrl+1, Alt+F1 (Shift tuşu temiz geçiş için ayrılmıştır)",
            FontSize = 12,
            Foreground = WpfTheme.TextSecondary,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 0)
        };

        var footer = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        if (allowClear)
        {
            var clearBtn = WpfTheme.CreateButton("Kısayolu Temizle", danger: true);
            clearBtn.Click += (_, _) =>
            {
                SelectedHotkey = null;
                WasCleared = true;
                DialogResult = true;
                Close();
            };
            Grid.SetColumn(clearBtn, 0);
            footer.Children.Add(clearBtn);
        }

        var rightButtons = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        var cancelBtn = WpfTheme.CreateButton("İptal");
        cancelBtn.IsCancel = true;
        cancelBtn.Margin = new Thickness(0, 0, 8, 0);

        _saveButton = WpfTheme.CreateButton("Kaydet", primary: true);
        _saveButton.IsEnabled = !string.IsNullOrWhiteSpace(currentHotkey);
        _saveButton.Click += (_, _) =>
        {
            SelectedHotkey = _capturedHotkey;
            DialogResult = true;
            Close();
        };

        rightButtons.Children.Add(cancelBtn);
        rightButtons.Children.Add(_saveButton);
        Grid.SetColumn(rightButtons, 2);
        footer.Children.Add(rightButtons);

        Grid.SetRow(headerBlock, 0);
        Grid.SetRow(subBlock, 1);
        Grid.SetRow(captureCard, 2);
        Grid.SetRow(_statusText, 3);
        Grid.SetRow(footer, 4);

        root.Children.Add(headerBlock);
        root.Children.Add(subBlock);
        root.Children.Add(captureCard);
        root.Children.Add(_statusText);
        root.Children.Add(footer);

        Content = root;
        PreviewKeyDown += OnCapturePreviewKeyDown;
    }

    private void OnCapturePreviewKeyDown(object sender, WpfKeyEventArgs e)
    {
        var wpfKey = e.Key == WpfKey.System ? e.SystemKey : e.Key;

        if (wpfKey == WpfKey.Escape)
        {
            return;
        }

        if (wpfKey == WpfKey.Enter && Keyboard.Modifiers == ModifierKeys.None && _saveButton.IsEnabled)
        {
            e.Handled = true;
            SelectedHotkey = _capturedHotkey;
            DialogResult = true;
            Close();
            return;
        }

        if (wpfKey is WpfKey.LeftCtrl or WpfKey.RightCtrl or
            WpfKey.LeftAlt or WpfKey.RightAlt or
            WpfKey.LeftShift or WpfKey.RightShift or
            WpfKey.LWin or WpfKey.RWin)
        {
            e.Handled = true;
            return;
        }

        e.Handled = true;

        uint modifiers = 0;
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            modifiers |= NativeWindowInterop.MOD_CONTROL;
        }
        if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0)
        {
            modifiers |= NativeWindowInterop.MOD_ALT;
        }
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
        {
            modifiers |= NativeWindowInterop.MOD_SHIFT;
        }

        var virtualKey = KeyInterop.VirtualKeyFromKey(wpfKey);
        var winFormsKey = (Keys)virtualKey;

        if (!HotkeyParser.TryBuild(modifiers, winFormsKey, out var parsed, out var error, allowShift: _allowShift))
        {
            _previewText.Text = HotkeyParser.Format(modifiers, winFormsKey);
            _previewText.Foreground = WpfTheme.Danger;
            _statusText.Text = error;
            _statusText.Foreground = WpfTheme.Danger;
            _saveButton.IsEnabled = false;
            return;
        }

        var conflict = _conflictChecker(parsed!.CanonicalText);
        if (!string.IsNullOrWhiteSpace(conflict))
        {
            _previewText.Text = parsed.CanonicalText;
            _previewText.Foreground = WpfTheme.Danger;
            _statusText.Text = conflict;
            _statusText.Foreground = WpfTheme.Danger;
            _saveButton.IsEnabled = false;
            return;
        }

        _capturedHotkey = parsed.CanonicalText;
        _previewText.Text = parsed.CanonicalText;

        if (CommonSystemHotkeys.Contains(parsed.CanonicalText))
        {
            var warningBrush = WpfTheme.IsDarkTheme ? AmberWarningDark : AmberWarningLight;
            _previewText.Foreground = warningBrush;
            _statusText.Text = "Uyarı: Bu kısayol diğer uygulamalardaki standart kısayollarla çakışabilir; Ctrl+Alt önerilir.";
            _statusText.Foreground = warningBrush;
        }
        else if (!_allowShift && HotkeyParser.TryGetSwitchVariant(parsed, out var switchVariant) && switchVariant is not null)
        {
            _previewText.Foreground = WpfTheme.Success;
            _statusText.Text = $"Kullanılabilir · Temiz Geçiş: {switchVariant.CanonicalText}. Kaydet'e basın.";
            _statusText.Foreground = WpfTheme.Success;
        }
        else
        {
            _previewText.Foreground = WpfTheme.Success;
            _statusText.Text = "Kısayol kullanılabilir. Kaydet'e basın.";
            _statusText.Foreground = WpfTheme.Success;
        }

        _saveButton.IsEnabled = true;
    }

    private static System.Windows.Media.SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var bsh = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b));
        bsh.Freeze();
        return bsh;
    }
}
