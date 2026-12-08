using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace Dafdefet
{
    sealed partial class MainWindow
    {
        private const int ImmersiveDarkMode = 20;
        private const int BorderColor = 34;
        private const int CaptionColor = 35;
        private const int CaptionTextColor = 36;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        private void ApplyCaption()
        {
            if (header == null) return;
            var handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero) return;
            var dark = Prefs.Theme == "dark" ? 1 : 0;
            DwmSetWindowAttribute(handle, ImmersiveDarkMode, ref dark, sizeof(int));
            SetChromeColor(handle, BorderColor, border);
            SetChromeColor(handle, CaptionColor, header.Background);
            SetChromeColor(handle, CaptionTextColor, ink);
        }

        private static void SetChromeColor(IntPtr handle, int attribute, Brush brush)
        {
            var solid = brush as SolidColorBrush;
            if (solid == null) return;
            var color = solid.Color;
            int value = color.R | color.G << 8 | color.B << 16;
            DwmSetWindowAttribute(handle, attribute, ref value, sizeof(int));
        }

        private static readonly ControlTemplate MenuSkin = ParseTemplate(@"
            <Border Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'
                BorderThickness='1' CornerRadius='10' Padding='5'>
                <ScrollViewer VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Disabled' MaxHeight='370'>
                    <ItemsPresenter KeyboardNavigation.DirectionalNavigation='Cycle'/>
                </ScrollViewer>
            </Border>", "ContextMenu", "");

        private static readonly ControlTemplate MenuItemSkin = ParseTemplate(@"
            <Grid>
                <Border x:Name='Row' CornerRadius='6' Padding='9,5' Background='Transparent' MinHeight='27'>
                    <DockPanel>
                        <TextBlock x:Name='Arrow' Text='‹' Margin='14,0,2,0' VerticalAlignment='Center'
                            DockPanel.Dock='Right' Visibility='Collapsed'/>
                        <ContentPresenter ContentSource='Header' RecognizesAccessKey='True' VerticalAlignment='Center'/>
                    </DockPanel>
                </Border>
                <Popup x:Name='PART_Popup' Placement='Left' IsOpen='{TemplateBinding IsSubmenuOpen}'
                    AllowsTransparency='True' Focusable='False'>
                    <Border Background='{DynamicResource DafdefetMenuSurface}' BorderBrush='{DynamicResource DafdefetMenuBorder}'
                        BorderThickness='1' CornerRadius='10' Padding='5' MinWidth='108'>
                        <ScrollViewer VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Disabled' MaxHeight='370'>
                            <ItemsPresenter KeyboardNavigation.DirectionalNavigation='Cycle'/>
                        </ScrollViewer>
                    </Border>
                </Popup>
            </Grid>", "MenuItem", @"
            <Trigger Property='HasItems' Value='True'><Setter TargetName='Arrow' Property='Visibility' Value='Visible'/></Trigger>
            <Trigger Property='IsHighlighted' Value='True'>
                <Setter TargetName='Row' Property='Background' Value='{DynamicResource DafdefetMenuFocus}'/>
            </Trigger>
            <Trigger Property='IsSubmenuOpen' Value='True'>
                <Setter TargetName='Row' Property='Background' Value='{DynamicResource DafdefetMenuFocus}'/>
            </Trigger>
            <Trigger Property='IsEnabled' Value='False'><Setter TargetName='Row' Property='Opacity' Value='.45'/></Trigger>");

        private ContextMenu ThemedMenu()
        {
            var menu = new ContextMenu { FlowDirection = FlowDirection.RightToLeft, Foreground = ink,
                Background = surface, BorderBrush = border, Template = MenuSkin };
            menu.Resources["DafdefetMenuSurface"] = surface;
            menu.Resources["DafdefetMenuBorder"] = border;
            menu.Resources["DafdefetMenuFocus"] = soft;
            var itemStyle = new Style(typeof(MenuItem));
            itemStyle.Setters.Add(new Setter(Control.TemplateProperty, MenuItemSkin));
            itemStyle.Setters.Add(new Setter(Control.ForegroundProperty, ink));
            menu.Resources[typeof(MenuItem)] = itemStyle;
            return menu;
        }
    }
}
