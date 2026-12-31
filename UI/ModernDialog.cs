using System.Windows;
using System.Windows.Controls;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;
using WpfOrientation = System.Windows.Controls.Orientation;
using WpfSolidBrush = System.Windows.Media.SolidColorBrush;

namespace DeskFreeze.UI;

public enum ModernDialogKind
{
    Info,
    Warning,
    Error,
    Confirm,
    DangerConfirm
}

public sealed class ModernDialog : Window
{
    private static readonly WpfBrush DangerSolidBg = Freeze(0xEF, 0x44, 0x44);
    private static readonly WpfBrush DangerSolidHover = Freeze(0xDC, 0x26, 0x26);
    private static readonly WpfBrush DangerSolidText = Freeze(0xFF, 0xFF, 0xFF);
    private static readonly WpfBrush WarningDarkColor = Freeze(0xFB, 0xBF, 0x24);
    private static readonly WpfBrush WarningLightColor = Freeze(0xD9, 0x77, 0x06);

    public bool Confirmed { get; private set; }

    private ModernDialog(
        string title,
        string message,
        ModernDialogKind kind,
        string primaryText,
        string? secondaryText)
    {
        Title = title;
        Width = 480;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 560;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        WpfTheme.ApplyWindowChrome(this);

        var (glyph, accentBrush) = kind switch
        {
            ModernDialogKind.Warning => ("⚠", WpfTheme.IsDarkTheme ? WarningDarkColor : WarningLightColor),
            ModernDialogKind.Error => ("✕", DangerSolidBg),
            ModernDialogKind.DangerConfirm => ("🗑", DangerSolidBg),
            ModernDialogKind.Confirm => ("?", WpfTheme.Accent),
            _ => ("ℹ", WpfTheme.Accent)
        };

        var root = new Grid { Margin = new Thickness(22, 20, 22, 18) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var bodyGrid = new Grid();
        bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var iconBadge = new Border
        {
            Width = 38,
            Height = 38,
            CornerRadius = new CornerRadius(10),
            Background = WpfTheme.BgCard,
            BorderBrush = accentBrush,
            BorderThickness = new Thickness(1.5),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 2, 14, 0),
            Child = new TextBlock
            {
                Text = glyph,
                FontSize = 17,
                FontWeight = FontWeights.Bold,
                Foreground = accentBrush,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        var textStack = new StackPanel();
        textStack.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = WpfTheme.TextPrimary,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        });

        var msgScroll = new ScrollViewer
        {
            MaxHeight = 320,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new TextBlock
            {
                Text = message,
                FontSize = 13,
                Foreground = WpfTheme.TextSecondary,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 20
            }
        };
        textStack.Children.Add(msgScroll);

        Grid.SetColumn(iconBadge, 0);
        Grid.SetColumn(textStack, 1);
        bodyGrid.Children.Add(iconBadge);
        bodyGrid.Children.Add(textStack);

        var buttonsPanel = new StackPanel
        {
            Orientation = WpfOrientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            Margin = new Thickness(0, 20, 0, 0)
        };

        if (!string.IsNullOrWhiteSpace(secondaryText))
        {
            var cancelBtn = WpfTheme.CreateButton(secondaryText, paddingH: 16, paddingV: 7);
            cancelBtn.IsCancel = true;
            cancelBtn.Margin = new Thickness(0, 0, 8, 0);
            cancelBtn.Click += (_, _) =>
            {
                Confirmed = false;
                DialogResult = false;
                Close();
            };
            buttonsPanel.Children.Add(cancelBtn);
        }

        var okBtn = kind == ModernDialogKind.DangerConfirm
            ? CreateDangerSolidButton(primaryText)
            : WpfTheme.CreateButton(primaryText, primary: true, paddingH: 18, paddingV: 7);
        okBtn.IsDefault = true;
        okBtn.IsCancel = string.IsNullOrWhiteSpace(secondaryText);
        okBtn.Click += (_, _) =>
        {
            Confirmed = true;
            DialogResult = true;
            Close();
        };
        buttonsPanel.Children.Add(okBtn);

        Grid.SetRow(bodyGrid, 0);
        Grid.SetRow(buttonsPanel, 1);
        root.Children.Add(bodyGrid);
        root.Children.Add(buttonsPanel);

        Content = root;
    }

    public static void ShowInfo(string title, string message, Window? owner = null)
        => ShowCore(title, message, ModernDialogKind.Info, "Tamam", null, owner);

    public static void ShowWarning(string title, string message, Window? owner = null)
        => ShowCore(title, message, ModernDialogKind.Warning, "Tamam", null, owner);

    public static void ShowError(string title, string message, Window? owner = null)
        => ShowCore(title, message, ModernDialogKind.Error, "Tamam", null, owner);

    public static bool Confirm(
        string title,
        string message,
        string confirmText = "Evet",
        string cancelText = "İptal",
        bool isDanger = false,
        Window? owner = null)
    {
        var kind = isDanger ? ModernDialogKind.DangerConfirm : ModernDialogKind.Confirm;
        return ShowCore(title, message, kind, confirmText, cancelText, owner);
    }

    private static bool ShowCore(
        string title,
        string message,
        ModernDialogKind kind,
        string primaryText,
        string? secondaryText,
        Window? owner)
    {
        var dialog = new ModernDialog(title, message, kind, primaryText, secondaryText);
        if (owner is not null && owner.IsVisible)
        {
            dialog.Owner = owner;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }

        dialog.ShowDialog();
        return dialog.Confirmed;
    }

    private static System.Windows.Controls.Button CreateDangerSolidButton(string text)
    {
        var template = new ControlTemplate(typeof(System.Windows.Controls.Button));
        var bd = new FrameworkElementFactory(typeof(Border), "bd");
        bd.SetValue(Border.BackgroundProperty, DangerSolidBg);
        bd.SetValue(Border.BorderBrushProperty, DangerSolidBg);
        bd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        bd.SetValue(Border.PaddingProperty, new Thickness(18, 7, 18, 7));

        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
        cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        bd.AppendChild(cp);
        template.VisualTree = bd;

        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, DangerSolidHover, "bd"));
        template.Triggers.Add(hover);

        var focus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
        focus.Setters.Add(new Setter(Border.BorderBrushProperty, DangerSolidText, "bd"));
        template.Triggers.Add(focus);

        return new System.Windows.Controls.Button
        {
            Content = text,
            Foreground = DangerSolidText,
            FontFamily = WpfTheme.UiFont,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Cursor = System.Windows.Input.Cursors.Hand,
            Template = template,
            Focusable = true
        };
    }

    private static WpfSolidBrush Freeze(byte r, byte g, byte b)
    {
        var brush = new WpfSolidBrush(WpfColor.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
