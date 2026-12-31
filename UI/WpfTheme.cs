using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DeskFreeze.Services;
using WpfBrush = System.Windows.Media.Brush;
using WpfButton = System.Windows.Controls.Button;
using WpfCheckBox = System.Windows.Controls.CheckBox;
using WpfColor = System.Windows.Media.Color;
using WpfCursors = System.Windows.Input.Cursors;
using WpfFontFamily = System.Windows.Media.FontFamily;
using WpfTextBox = System.Windows.Controls.TextBox;

namespace DeskFreeze.UI;

internal static class WpfTheme
{
    // Dark palette
    private static readonly WpfBrush DarkBgMain = FreezeBrush(0x0B, 0x11, 0x20);
    private static readonly WpfBrush DarkBgSidebar = FreezeBrush(0x0F, 0x17, 0x2A);
    private static readonly WpfBrush DarkBgCard = FreezeBrush(0x1E, 0x29, 0x3B);
    private static readonly WpfBrush DarkBgCardHover = FreezeBrush(0x26, 0x34, 0x49);
    private static readonly WpfBrush DarkBorderSubtle = FreezeBrush(0x33, 0x41, 0x55);
    private static readonly WpfBrush DarkAccent = FreezeBrush(0x38, 0xBD, 0xF8);
    private static readonly WpfBrush DarkAccentHover = FreezeBrush(0x7D, 0xD3, 0xFC);
    private static readonly WpfBrush DarkAccentDarkText = FreezeBrush(0x08, 0x2F, 0x49);
    private static readonly WpfBrush DarkAccentPillBg = FreezeBrush(0x0C, 0x4A, 0x6E);
    private static readonly WpfBrush DarkTextPrimary = FreezeBrush(0xF8, 0xFA, 0xFC);
    private static readonly WpfBrush DarkTextSecondary = FreezeBrush(0x94, 0xA3, 0xB8);
    private static readonly WpfBrush DarkDanger = FreezeBrush(0xF8, 0x71, 0x71);
    private static readonly WpfBrush DarkSuccess = FreezeBrush(0x34, 0xD3, 0x99);
    private static readonly WpfBrush DarkBadgeBg = FreezeBrush(0x0F, 0x17, 0x2A);

    // Light palette (high-contrast Slate / Sky)
    private static readonly WpfBrush LightBgMain = FreezeBrush(0xF8, 0xFA, 0xFC);
    private static readonly WpfBrush LightBgSidebar = FreezeBrush(0xF1, 0xF5, 0xF9);
    private static readonly WpfBrush LightBgCard = FreezeBrush(0xFF, 0xFF, 0xFF);
    private static readonly WpfBrush LightBgCardHover = FreezeBrush(0xE2, 0xE8, 0xF0);
    private static readonly WpfBrush LightBorderSubtle = FreezeBrush(0xCB, 0xD5, 0xE1);
    private static readonly WpfBrush LightAccent = FreezeBrush(0x02, 0x84, 0xC7);
    private static readonly WpfBrush LightAccentHover = FreezeBrush(0x03, 0x69, 0xA1);
    private static readonly WpfBrush LightAccentDarkText = FreezeBrush(0xFF, 0xFF, 0xFF);
    private static readonly WpfBrush LightAccentPillBg = FreezeBrush(0xE0, 0xF2, 0xFE);
    private static readonly WpfBrush LightTextPrimary = FreezeBrush(0x0F, 0x17, 0x2A);
    private static readonly WpfBrush LightTextSecondary = FreezeBrush(0x47, 0x55, 0x69);
    private static readonly WpfBrush LightDanger = FreezeBrush(0xDC, 0x26, 0x26);
    private static readonly WpfBrush LightSuccess = FreezeBrush(0x05, 0x96, 0x69);
    private static readonly WpfBrush LightBadgeBg = FreezeBrush(0xE2, 0xE8, 0xF0);

    public static bool IsDarkTheme { get; private set; } = true;

    public static WpfBrush BgMain { get; private set; } = DarkBgMain;
    public static WpfBrush BgSidebar { get; private set; } = DarkBgSidebar;
    public static WpfBrush BgCard { get; private set; } = DarkBgCard;
    public static WpfBrush BgCardHover { get; private set; } = DarkBgCardHover;
    public static WpfBrush BorderSubtle { get; private set; } = DarkBorderSubtle;
    public static WpfBrush Accent { get; private set; } = DarkAccent;
    public static WpfBrush AccentHover { get; private set; } = DarkAccentHover;
    public static WpfBrush AccentDarkText { get; private set; } = DarkAccentDarkText;
    public static WpfBrush AccentPillBg { get; private set; } = DarkAccentPillBg;
    public static WpfBrush TextPrimary { get; private set; } = DarkTextPrimary;
    public static WpfBrush TextSecondary { get; private set; } = DarkTextSecondary;
    public static WpfBrush Danger { get; private set; } = DarkDanger;
    public static WpfBrush Success { get; private set; } = DarkSuccess;
    public static WpfBrush BadgeBg { get; private set; } = DarkBadgeBg;

    public static void ApplyTheme(string? theme)
    {
        var isLight = string.Equals(theme, DeskFreeze.Models.AppSettings.ThemeLight, StringComparison.OrdinalIgnoreCase);
        IsDarkTheme = !isLight;

        BgMain = isLight ? LightBgMain : DarkBgMain;
        BgSidebar = isLight ? LightBgSidebar : DarkBgSidebar;
        BgCard = isLight ? LightBgCard : DarkBgCard;
        BgCardHover = isLight ? LightBgCardHover : DarkBgCardHover;
        BorderSubtle = isLight ? LightBorderSubtle : DarkBorderSubtle;
        Accent = isLight ? LightAccent : DarkAccent;
        AccentHover = isLight ? LightAccentHover : DarkAccentHover;
        AccentDarkText = isLight ? LightAccentDarkText : DarkAccentDarkText;
        AccentPillBg = isLight ? LightAccentPillBg : DarkAccentPillBg;
        TextPrimary = isLight ? LightTextPrimary : DarkTextPrimary;
        TextSecondary = isLight ? LightTextSecondary : DarkTextSecondary;
        Danger = isLight ? LightDanger : DarkDanger;
        Success = isLight ? LightSuccess : DarkSuccess;
        BadgeBg = isLight ? LightBadgeBg : DarkBadgeBg;
    }

    public static readonly WpfFontFamily UiFont = new("Segoe UI Variable Text, Segoe UI");

    private static readonly Lazy<ImageSource?> CachedAppLogo = new(() => ConvertIcon(AppIcon.Get(), 64));

    public static ImageSource? AppLogo => CachedAppLogo.Value;

    public static void ApplyCrispRendering(Window window)
    {
        window.UseLayoutRounding = true;
        window.SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(window, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(window, TextRenderingMode.ClearType);
        RenderOptions.SetBitmapScalingMode(window, BitmapScalingMode.HighQuality);
    }

    public static void ApplyWindowChrome(Window window)
    {
        ApplyCrispRendering(window);
        window.Background = BgMain;
        window.Foreground = TextPrimary;
        window.FontFamily = UiFont;
        window.FontSize = 13;
        if (AppLogo is not null)
        {
            window.Icon = AppLogo;
        }

        ApplyDarkControlResources(window.Resources);

        window.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            NativeWindowInterop.ApplyDarkTitleBar(hwnd, IsDarkTheme);
        };
    }

    public static void ApplyDarkControlResources(ResourceDictionary resources)
    {
        // Koyu tema ToolTip stili
        var tipStyle = new Style(typeof(System.Windows.Controls.ToolTip));
        tipStyle.Setters.Add(new Setter(System.Windows.Controls.Control.BackgroundProperty, BgSidebar));
        tipStyle.Setters.Add(new Setter(System.Windows.Controls.Control.ForegroundProperty, TextPrimary));
        tipStyle.Setters.Add(new Setter(System.Windows.Controls.Control.BorderBrushProperty, BorderSubtle));
        tipStyle.Setters.Add(new Setter(System.Windows.Controls.Control.BorderThicknessProperty, new Thickness(1)));
        tipStyle.Setters.Add(new Setter(System.Windows.Controls.Control.PaddingProperty, new Thickness(10, 6, 10, 6)));
        tipStyle.Setters.Add(new Setter(System.Windows.Controls.Control.FontFamilyProperty, UiFont));
        tipStyle.Setters.Add(new Setter(System.Windows.Controls.Control.FontSizeProperty, 12.0));
        resources[typeof(System.Windows.Controls.ToolTip)] = tipStyle;

        // Tema uyumlu ince ScrollBar stili
        var thumbBg = IsDarkTheme ? "#334155" : "#94A3B8";
        var thumbHoverBg = IsDarkTheme ? "#64748B" : "#64748B";
        var scrollBarStyleXaml = $$"""
            <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                   xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                   TargetType="ScrollBar">
                <Setter Property="Width" Value="10"/>
                <Setter Property="MinWidth" Value="10"/>
                <Setter Property="Background" Value="Transparent"/>
                <Setter Property="Template">
                    <Setter.Value>
                        <ControlTemplate TargetType="ScrollBar">
                            <Grid Background="Transparent">
                                <Track x:Name="PART_Track" IsDirectionReversed="True">
                                    <Track.Thumb>
                                        <Thumb>
                                            <Thumb.Template>
                                                <ControlTemplate TargetType="Thumb">
                                                    <Border x:Name="thumbBd" Background="{{thumbBg}}" CornerRadius="4" Margin="2"/>
                                                    <ControlTemplate.Triggers>
                                                        <Trigger Property="IsMouseOver" Value="True">
                                                            <Setter TargetName="thumbBd" Property="Background" Value="{{thumbHoverBg}}"/>
                                                        </Trigger>
                                                    </ControlTemplate.Triggers>
                                                </ControlTemplate>
                                            </Thumb.Template>
                                        </Thumb>
                                    </Track.Thumb>
                                </Track>
                            </Grid>
                        </ControlTemplate>
                    </Setter.Value>
                </Setter>
            </Style>
            """;

        if (System.Windows.Markup.XamlReader.Parse(scrollBarStyleXaml) is Style sbStyle)
        {
            resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = sbStyle;
        }
    }

    public static WpfButton CreateButton(
        string text,
        bool primary = false,
        bool danger = false,
        double paddingH = 14,
        double paddingV = 7)
    {
        var bg = primary ? Accent : BgCard;
        var hoverBg = primary ? AccentHover : BgCardHover;
        var fg = primary ? AccentDarkText : (danger ? Danger : TextPrimary);
        var border = primary ? Accent : BorderSubtle;

        var template = new ControlTemplate(typeof(WpfButton));
        var borderFactory = new FrameworkElementFactory(typeof(Border), "bd");
        borderFactory.SetValue(Border.BackgroundProperty, bg);
        borderFactory.SetValue(Border.BorderBrushProperty, border);
        borderFactory.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        borderFactory.SetValue(Border.PaddingProperty, new Thickness(paddingH, paddingV, paddingH, paddingV));

        var presenterFactory = new FrameworkElementFactory(typeof(ContentPresenter));
        presenterFactory.SetValue(FrameworkElement.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
        presenterFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        borderFactory.AppendChild(presenterFactory);
        template.VisualTree = borderFactory;

        var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, hoverBg, "bd"));
        template.Triggers.Add(hoverTrigger);

        var focusTrigger = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
        focusTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, primary ? TextPrimary : AccentHover, "bd"));
        template.Triggers.Add(focusTrigger);

        var disabledTrigger = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabledTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45, "bd"));
        template.Triggers.Add(disabledTrigger);

        return new WpfButton
        {
            Content = text,
            Foreground = fg,
            FontFamily = UiFont,
            FontSize = 13,
            FontWeight = primary ? FontWeights.SemiBold : FontWeights.Medium,
            Cursor = WpfCursors.Hand,
            Template = template,
            Focusable = true
        };
    }

    public static (Border Container, WpfTextBox TextBox) CreateRoundedTextBox(
        string placeholder,
        string initialText = "",
        bool multiline = false,
        double minHeight = 36)
    {
        var grid = new Grid();

        var textBox = new WpfTextBox
        {
            Text = initialText,
            Background = System.Windows.Media.Brushes.Transparent,
            Foreground = TextPrimary,
            CaretBrush = Accent,
            SelectionBrush = Accent,
            BorderThickness = new Thickness(0),
            FontFamily = UiFont,
            FontSize = 13,
            VerticalContentAlignment = multiline ? VerticalAlignment.Top : VerticalAlignment.Center,
            AcceptsReturn = multiline,
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
            VerticalScrollBarVisibility = multiline ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden,
            Padding = new Thickness(10, multiline ? 8 : 6, 10, multiline ? 8 : 6),
            MinHeight = minHeight
        };

        var placeholderBlock = new TextBlock
        {
            Text = placeholder,
            Foreground = TextSecondary,
            FontFamily = UiFont,
            FontSize = 13,
            IsHitTestVisible = false,
            Margin = new Thickness(12, multiline ? 9 : 0, 10, 0),
            VerticalAlignment = multiline ? VerticalAlignment.Top : VerticalAlignment.Center,
            Visibility = string.IsNullOrEmpty(initialText) ? Visibility.Visible : Visibility.Collapsed
        };

        textBox.TextChanged += (_, _) =>
        {
            placeholderBlock.Visibility = string.IsNullOrEmpty(textBox.Text)
                ? Visibility.Visible
                : Visibility.Collapsed;
        };

        grid.Children.Add(placeholderBlock);
        grid.Children.Add(textBox);

        var border = new Border
        {
            Background = BgCard,
            BorderBrush = BorderSubtle,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Child = grid
        };

        textBox.GotKeyboardFocus += (_, _) => border.BorderBrush = Accent;
        textBox.LostKeyboardFocus += (_, _) => border.BorderBrush = BorderSubtle;

        return (border, textBox);
    }

    public static WpfCheckBox CreateModernCheckBox(bool isChecked)
    {
        var template = new ControlTemplate(typeof(WpfCheckBox));
        var boxFactory = new FrameworkElementFactory(typeof(Border), "box");
        boxFactory.SetValue(FrameworkElement.WidthProperty, 18.0);
        boxFactory.SetValue(FrameworkElement.HeightProperty, 18.0);
        boxFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
        boxFactory.SetValue(Border.BackgroundProperty, BgMain);
        boxFactory.SetValue(Border.BorderBrushProperty, BorderSubtle);
        boxFactory.SetValue(Border.BorderThicknessProperty, new Thickness(1.5));

        var checkMark = new FrameworkElementFactory(typeof(TextBlock), "mark");
        checkMark.SetValue(TextBlock.TextProperty, "✓");
        checkMark.SetValue(TextBlock.ForegroundProperty, AccentDarkText);
        checkMark.SetValue(TextBlock.FontSizeProperty, 12.0);
        checkMark.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
        checkMark.SetValue(FrameworkElement.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
        checkMark.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        checkMark.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
        boxFactory.AppendChild(checkMark);

        template.VisualTree = boxFactory;

        var checkedTrigger = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
        checkedTrigger.Setters.Add(new Setter(Border.BackgroundProperty, Accent, "box"));
        checkedTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, Accent, "box"));
        checkedTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "mark"));
        template.Triggers.Add(checkedTrigger);

        return new WpfCheckBox
        {
            IsChecked = isChecked,
            Template = template,
            Cursor = WpfCursors.Hand,
            VerticalAlignment = VerticalAlignment.Center
        };
    }

    public static WpfCheckBox CreateToggleSwitch(bool isChecked)
    {
        var template = new ControlTemplate(typeof(WpfCheckBox));
        var track = new FrameworkElementFactory(typeof(Border), "track");
        track.SetValue(FrameworkElement.WidthProperty, 42.0);
        track.SetValue(FrameworkElement.HeightProperty, 22.0);
        track.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
        track.SetValue(Border.BackgroundProperty, BorderSubtle);
        track.SetValue(Border.PaddingProperty, new Thickness(3));

        var thumb = new FrameworkElementFactory(typeof(Border), "thumb");
        thumb.SetValue(FrameworkElement.WidthProperty, 16.0);
        thumb.SetValue(FrameworkElement.HeightProperty, 16.0);
        thumb.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        thumb.SetValue(Border.BackgroundProperty, TextPrimary);
        thumb.SetValue(FrameworkElement.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Left);
        thumb.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

        track.AppendChild(thumb);
        template.VisualTree = track;

        var checkedTrigger = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
        checkedTrigger.Setters.Add(new Setter(Border.BackgroundProperty, Accent, "track"));
        checkedTrigger.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Right, "thumb"));
        checkedTrigger.Setters.Add(new Setter(Border.BackgroundProperty, AccentDarkText, "thumb"));
        template.Triggers.Add(checkedTrigger);

        var focusTrigger = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
        focusTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, AccentHover, "track"));
        focusTrigger.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(1), "track"));
        template.Triggers.Add(focusTrigger);

        return new WpfCheckBox
        {
            IsChecked = isChecked,
            Template = template,
            Cursor = WpfCursors.Hand,
            VerticalAlignment = VerticalAlignment.Center
        };
    }

    public static Border CreatePillBadge(string text, WpfBrush? background = null, WpfBrush? foreground = null)
    {
        return new Border
        {
            Background = background ?? BadgeBg,
            BorderBrush = BorderSubtle,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 2, 8, 2),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = text,
                Foreground = foreground ?? TextSecondary,
                FontSize = 11,
                FontWeight = FontWeights.Medium
            }
        };
    }

    private const int MaxCachedIcons = 64;
    private static readonly ConcurrentDictionary<string, ImageSource?> FileIconCache = new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource? ExtractFileIcon(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return null;
        }

        if (FileIconCache.TryGetValue(exePath, out var cached))
        {
            return cached;
        }

        if (!File.Exists(exePath))
        {
            return null;
        }

        ImageSource? loaded = null;
        try
        {
            if (exePath.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
            {
                using var ico = new System.Drawing.Icon(exePath);
                loaded = ConvertIcon(ico);
            }
            else
            {
                using var icon = System.Drawing.Icon.ExtractAssociatedIcon(exePath);
                loaded = icon is null ? null : ConvertIcon(icon);
            }
        }
        catch
        {
            loaded = null;
        }

        if (FileIconCache.Count >= MaxCachedIcons)
        {
            FileIconCache.Clear();
        }

        FileIconCache[exePath] = loaded;
        return loaded;
    }

    public static ImageSource? ConvertIcon(System.Drawing.Icon icon, int size = 32)
    {
        try
        {
            var src = Imaging.CreateBitmapSourceFromHIcon(
                icon.Handle,
                Int32Rect.Empty,
                BitmapSizeOptions.FromWidthAndHeight(size, size));
            src.Freeze();
            return src;
        }
        catch
        {
            return null;
        }
    }

    private static SolidColorBrush FreezeBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(WpfColor.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
