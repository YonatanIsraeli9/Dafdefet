using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace Dafdefet
{
    sealed partial class MainWindow
    {
        // Keep brushes shared by the current controls and FlowDocuments so color changes preserve their layout.
        private static readonly DependencyProperty PaletteColorProperty = DependencyProperty.RegisterAttached(
            "PaletteColor", typeof(Color), typeof(MainWindow));
        private readonly SolidColorBrush backdrop = PaletteBrush(), surface = PaletteBrush(),
            ink = PaletteBrush(), muted = PaletteBrush(), border = PaletteBrush(),
            accent = PaletteBrush(), accentInk = PaletteBrush(), soft = PaletteBrush(),
            paper = PaletteBrush(), headerFill = PaletteBrush(), readerChrome = PaletteBrush(),
            shelfAccent = PaletteBrush(), accentText = PaletteBrush(), track = PaletteBrush(),
            pageInk = PaletteBrush(), clockFill = PaletteBrush(), clockMark = PaletteBrush(),
            sparkFill = PaletteBrush(), sparkMark = PaletteBrush();
        private Border header;
        private ControlTemplate buttonSkin, capsuleSkin;
        private static readonly Dictionary<string, Geometry> iconPaths = new Dictionary<string, Geometry>();
        private static readonly DropShadowEffect cardShadow = Shadow(13, 4, .16);
        private static readonly DropShadowEffect popoverShadow = Shadow(22, 7, .20);
        private const string XamlNamespaces = @" xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
            xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'";

        private static readonly ControlTemplate EntrySkin = ParseTemplate(@"
            <Border x:Name='Frame' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'
                BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='11' SnapsToDevicePixels='True'>
                <ScrollViewer x:Name='PART_ContentHost' Margin='{TemplateBinding Padding}' />
            </Border>", "TextBox", @"
            <Trigger Property='IsKeyboardFocusWithin' Value='True'>
                <Setter TargetName='Frame' Property='BorderBrush' Value='{DynamicResource DafdefetAccent}'/>
            </Trigger>");

        private static readonly ControlTemplate ChoiceSkin = ParseTemplate(@"
            <Grid>
                <Border x:Name='Frame' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'
                    BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='10' />
                <ToggleButton Focusable='False' ClickMode='Press'
                    IsChecked='{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}'>
                    <ToggleButton.Template>
                        <ControlTemplate TargetType='ToggleButton'>
                            <Border Background='Transparent'/>
                        </ControlTemplate>
                    </ToggleButton.Template>
                </ToggleButton>
                <Grid IsHitTestVisible='False' Margin='{TemplateBinding Padding}'>
                    <Grid.ColumnDefinitions><ColumnDefinition Width='*'/><ColumnDefinition Width='18'/></Grid.ColumnDefinitions>
                    <ContentPresenter VerticalAlignment='Center' Content='{TemplateBinding SelectionBoxItem}'
                        ContentTemplate='{TemplateBinding SelectionBoxItemTemplate}' Margin='0,0,6,0'/>
                    <Path Grid.Column='1' HorizontalAlignment='Center' VerticalAlignment='Center' Data='M 0,0 L 4,4 8,0'
                        Stroke='{TemplateBinding Foreground}' StrokeThickness='1.35' StrokeStartLineCap='Round' StrokeEndLineCap='Round' />
                </Grid>
                <Popup x:Name='PART_Popup' IsOpen='{TemplateBinding IsDropDownOpen}' Placement='Bottom'
                    AllowsTransparency='True' Focusable='False' PopupAnimation='Fade'>
                    <Border Margin='0,4,0,0' MinWidth='{TemplateBinding ActualWidth}' Background='{TemplateBinding Background}'
                        BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' CornerRadius='12'
                        Padding='4' MaxHeight='{TemplateBinding MaxDropDownHeight}'>
                        <ScrollViewer CanContentScroll='True' VerticalScrollBarVisibility='Auto'>
                            <ItemsPresenter KeyboardNavigation.DirectionalNavigation='Contained'/>
                        </ScrollViewer>
                    </Border>
                </Popup>
            </Grid>", "ComboBox", @"
            <Trigger Property='IsKeyboardFocusWithin' Value='True'>
                <Setter TargetName='Frame' Property='BorderBrush' Value='{DynamicResource DafdefetAccent}'/>
            </Trigger>
            <Trigger Property='IsMouseOver' Value='True'>
                <Setter TargetName='Frame' Property='Background' Value='{DynamicResource DafdefetQuiet}'/>
            </Trigger>");

        private static readonly ControlTemplate ChoiceItemSkin = ParseTemplate(@"
            <Border x:Name='Item' CornerRadius='7' Margin='1,1' Padding='9,6' Background='Transparent'>
                <ContentPresenter VerticalAlignment='Center'/>
            </Border>", "ComboBoxItem", @"
            <Trigger Property='IsHighlighted' Value='True'>
                <Setter TargetName='Item' Property='Background' Value='{DynamicResource DafdefetQuiet}'/>
            </Trigger>
            <Trigger Property='IsSelected' Value='True'>
                <Setter TargetName='Item' Property='Background' Value='{DynamicResource DafdefetQuiet}'/>
            </Trigger>");

        private static readonly ControlTemplate MeterSkin = ParseTemplate(@"
            <Grid Height='20'>
                <Border Height='4' CornerRadius='2' Background='{TemplateBinding Background}' VerticalAlignment='Center'/>
                <Track x:Name='PART_Track'>
                    <Track.DecreaseRepeatButton>
                        <RepeatButton Command='{x:Static Slider.DecreaseLarge}' Focusable='False'>
                            <RepeatButton.Template>
                                <ControlTemplate TargetType='RepeatButton'>
                                    <Border Background='Transparent' Height='20'>
                                        <Border Height='4' CornerRadius='2' VerticalAlignment='Center'
                                            Background='{Binding Foreground, RelativeSource={RelativeSource AncestorType=Slider}}'/>
                                    </Border>
                                </ControlTemplate>
                            </RepeatButton.Template>
                        </RepeatButton>
                    </Track.DecreaseRepeatButton>
                    <Track.IncreaseRepeatButton>
                        <RepeatButton Command='{x:Static Slider.IncreaseLarge}' Focusable='False'>
                            <RepeatButton.Template><ControlTemplate TargetType='RepeatButton'>
                                <Border Background='Transparent' Height='20'/>
                            </ControlTemplate></RepeatButton.Template>
                        </RepeatButton>
                    </Track.IncreaseRepeatButton>
                    <Track.Thumb>
                        <Thumb Width='13' Height='13'>
                            <Thumb.Template><ControlTemplate TargetType='Thumb'>
                                <Ellipse Fill='{Binding Foreground, RelativeSource={RelativeSource AncestorType=Slider}}'
                                    Stroke='{DynamicResource DafdefetSurface}' StrokeThickness='1'/>
                            </ControlTemplate></Thumb.Template>
                        </Thumb>
                    </Track.Thumb>
                </Track>
            </Grid>", "Slider", "");

        private static ControlTemplate ParseTemplate(string visualTree, string type, string triggers)
        {
            var markup = "<ControlTemplate" + XamlNamespaces + " TargetType='" + type + "'>" + visualTree +
                "<ControlTemplate.Triggers>" + triggers + "</ControlTemplate.Triggers></ControlTemplate>";
            return (ControlTemplate)XamlReader.Parse(markup);
        }

        private void InitializePaletteResources()
        {
            Resources["DafdefetAccent"] = accent;
            Resources["DafdefetQuiet"] = soft;
            Resources["DafdefetSurface"] = surface;
            Resources["DafdefetScrollTrack"] = readerChrome;
            Resources["DafdefetScrollThumb"] = muted;
            Resources[typeof(ScrollBar)] = scrollBarStyle ?? (scrollBarStyle = CreateScrollBarStyle());
        }

        private void ApplyPalette()
        {
            var dark = Prefs.Theme == "dark";
            var sepia = Prefs.Theme == "sepia";
            backdrop.SetValue(PaletteColorProperty, FilteredColor(dark ? "#1E212B" : sepia ? "#F1ECE2" : "#F1EFE8", dark ? "#222328" : sepia ? "#F3ECE0" : "#F4F0E3"));
            surface.SetValue(PaletteColorProperty, FilteredColor(dark ? "#282D3A" : sepia ? "#FBF6EC" : "#FAF8F2", dark ? "#2D3037" : sepia ? "#FCF5E7" : "#FBF7EB"));
            headerFill.SetValue(PaletteColorProperty, FilteredColor(dark ? "#252935" : sepia ? "#F9F3E8" : "#FCFAF5", dark ? "#292B32" : sepia ? "#FBF3E3" : "#FCF8EB"));
            SetPaletteColor(readerChrome, dark ? "#282D3A" : sepia ? "#F8F0E1" : "#FFFDF8");
            SetPaletteColor(ink, dark ? "#F4F0F9" : sepia ? "#3A3023" : "#27251F");
            SetPaletteColor(pageInk, dark ? "#EEEAF3" : sepia ? "#493F31" : "#39362E");
            SetPaletteColor(muted, dark ? "#C1C5D5" : sepia ? "#74634A" : "#6F695D");
            SetPaletteColor(border, dark ? "#444A5B" : sepia ? "#E3D8C3" : "#E3DFD5");
            SetPaletteColor(accent, dark ? "#D8BCEB" : sepia ? "#82643C" : "#72548B");
            SetPaletteColor(accentText, dark ? "#E2CAEF" : sepia ? "#755833" : "#614475");
            SetPaletteColor(accentInk, dark ? "#262017" : "#FFFFFF");
            SetPaletteColor(soft, dark ? "#38354A" : sepia ? "#EFE5D2" : "#EEE4F2");
            SetPaletteColor(track, dark ? "#4B4D62" : sepia ? "#E1D5BF" : "#E1DDD3");
            SetPaletteColor(paper, dark ? "#232631" : sepia ? "#F5EFDF" : "#F8F5EC");
            SetPaletteColor(shelfAccent, dark ? "#A6977C" : sepia ? "#A48859" : "#9982AA");
            SetPaletteColor(clockFill, dark ? "#314546" : "#E3EFE8");
            SetPaletteColor(clockMark, dark ? "#B3DBCF" : "#32645B");
            SetPaletteColor(sparkFill, dark ? "#4A3D35" : "#F5E8D1");
            SetPaletteColor(sparkMark, dark ? "#F2CF99" : "#785322");
            ApplyScrollBarTheme(dark);
        }

        private static SolidColorBrush PaletteBrush()
        {
            // WPF can freeze a brush when a template uses it as a resource. A bound brush stays live.
            var brush = new SolidColorBrush();
            BindingOperations.SetBinding(brush, SolidColorBrush.ColorProperty,
                new Binding { Source = brush, Path = new PropertyPath(PaletteColorProperty), Mode = BindingMode.OneWay });
            return brush;
        }

        private static void SetPaletteColor(SolidColorBrush brush, string hex)
        {
            brush.SetValue(PaletteColorProperty, ParseColor(hex));
        }

        private static Color ParseColor(string hex)
        {
            return (Color)ColorConverter.ConvertFromString(hex);
        }

        private Color FilteredColor(string normal, string medium)
        {
            var strength = Prefs.FilterLevel * .5;
            var from = ParseColor(normal);
            if (strength == 0) return from;
            var to = ParseColor(medium);
            Func<byte, byte, byte> mix = (a, b) => (byte)Math.Max(0, Math.Min(255,
                a + Math.Round((b - a) * strength, MidpointRounding.AwayFromZero)));
            return System.Windows.Media.Color.FromRgb(mix(from.R, to.R), mix(from.G, to.G), mix(from.B, to.B));
        }

        private static DropShadowEffect Shadow(double radius, double depth, double opacity)
        {
            var effect = new DropShadowEffect { Color = (Color)ColorConverter.ConvertFromString("#463926"),
                BlurRadius = radius, ShadowDepth = depth, Direction = 270, Opacity = opacity };
            effect.Freeze();
            return effect;
        }

        private Button WithIcon(string label, string glyph, Action action, bool primary = false, bool iconOnly = false)
        {
            var button = Button("", action, primary);
            var content = Stack(Orientation.Horizontal);
            var icon = Glyph(glyph, primary ? accentInk : accentText, 16);
            content.Children.Add(icon);
            if (!iconOnly)
            {
                icon.Margin = new Thickness(0, 0, 8, 0);
                content.Children.Add(Text(label, 14, primary ? accentInk : ink, true));
            }
            else
            {
                button.Padding = new Thickness(10, 7, 10, 7);
                button.MinWidth = 38;
            }
            button.Content = content;
            button.ToolTip = label;
            AutomationProperties.SetName(button, label);
            return button;
        }

        private Button QuietButton(string label, Action action, bool selected = false, bool pill = false)
        {
            var button = Button(label, action);
            button.Background = selected ? soft : Brushes.Transparent;
            button.BorderBrush = selected && pill ? border : Brushes.Transparent;
            button.Foreground = selected ? accentText : muted;
            if (pill) button.Template = RoundedButtonSkin(true);
            return button;
        }

        private ControlTemplate RoundedButtonSkin(bool capsule = false)
        {
            if (capsule) return capsuleSkin ?? (capsuleSkin = ButtonTemplate(22));
            return buttonSkin ?? (buttonSkin = ButtonTemplate(11));
        }

        private Slider StyleMeter(Slider slider)
        {
            slider.Template = MeterSkin;
            slider.Foreground = accent;
            slider.Background = track;
            slider.FlowDirection = FlowDirection.LeftToRight;
            slider.IsMoveToPointEnabled = true;
            return slider;
        }

        private Border IconTile(string glyph, double side = 39)
        {
            var fill = glyph == "clock" ? clockFill : glyph == "spark" ? sparkFill : soft;
            var mark = glyph == "clock" ? clockMark : glyph == "spark" ? sparkMark : accentText;
            return new Border { Width = side, Height = side, Background = fill, CornerRadius = new CornerRadius(12),
                Child = Glyph(glyph, mark, side >= 54 ? 28 : 18) };
        }

        private static FrameworkElement Glyph(string name, Brush brush, double size = 18)
        {
            Geometry geometry;
            if (!iconPaths.TryGetValue(name, out geometry))
            {
                string points;
                switch (name)
                {
                    case "book": points = "M3,5 C7,4 9,5 12,7 C15,5 17,4 21,5 L21,18 C17,17 15,18 12,20 C9,18 7,17 3,18 Z M12,7 L12,20"; break;
                    case "shelf": points = "M4,4 L4,19 M8,5 L8,19 M12,4 L12,19 M15,5 L19,4 22,18 18,19 Z"; break;
                    case "clock": points = "M12,3 A9,9 0 1 1 11.99,3 M12,7 L12,12 16,14"; break;
                    case "spark": points = "M12,2 C13,8 16,11 22,12 C16,13 13,16 12,22 C11,16 8,13 2,12 C8,11 11,8 12,2 Z"; break;
                    case "search": points = "M10.5,4 A6.5,6.5 0 1 1 10.49,4 M15.4,15.4 L21,21"; break;
                    case "settings": points = "M3,6 L21,6 M3,12 L21,12 M3,18 L21,18 M8,3.5 L8,8.5 M16,9.5 L16,14.5 M10,15.5 L10,20.5"; break;
                    case "folder": points = "M3,7 L9,7 11,9 21,9 21,19 3,19 Z M3,7 L3,5 9,5 11,7 20,7 20,9"; break;
                    case "plus": points = "M12,5 L12,19 M5,12 L19,12"; break;
                    case "close": points = "M6,6 L18,18 M6,18 L18,6"; break;
                    case "toc": points = "M8,6 L21,6 M8,12 L21,12 M8,18 L21,18 M3,6 L4,6 M3,12 L4,12 M3,18 L4,18"; break;
                    case "spread": points = "M3,5 L21,5 21,19 3,19 Z M12,5 L12,19"; break;
                    case "bookmark": points = "M7,4 L17,4 17,21 12,17 7,21 Z"; break;
                    case "focus": points = "M9,4 L4,4 4,9 M15,4 L20,4 20,9 M4,15 L4,20 9,20 M20,15 L20,20 15,20"; break;
                    case "back": points = "M4,12 L20,12 M14,6 L20,12 14,18"; break;
                    default: points = "M4,7 L20,7 M4,12 L20,12 M4,17 L20,17"; break;
                }
                geometry = Geometry.Parse(points);
                geometry.Freeze();
                iconPaths.Add(name, geometry);
            }
            var stroke = new Path { Data = geometry, Stroke = brush, StrokeThickness = 1.65,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = false };
            var bounds = new Grid { Width = 24, Height = 24 };
            bounds.Children.Add(stroke);
            return new Viewbox { Width = size, Height = size, Child = bounds, VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center, FlowDirection = FlowDirection.LeftToRight, IsHitTestVisible = false };
        }
    }
}
