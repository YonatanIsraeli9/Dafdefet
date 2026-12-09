using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;

namespace Dafdefet
{
    sealed partial class MainWindow
    {
        private static readonly DependencyProperty UseDarkScrollBarProperty = DependencyProperty.RegisterAttached(
            "UseDarkScrollBar", typeof(bool), typeof(MainWindow),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));
        private static Style scrollBarStyle;

        private void ApplyScrollBarTheme(bool dark)
        {
            SetValue(UseDarkScrollBarProperty, dark && !SystemParameters.HighContrast);
        }

        private static Style CreateScrollBarStyle()
        {
            var template = (ControlTemplate)XamlReader.Parse("<ControlTemplate" + XamlNamespaces + @" TargetType='ScrollBar'>
                <DockPanel Background='{DynamicResource DafdefetScrollTrack}' SnapsToDevicePixels='True'>
                    <DockPanel.Resources>
                        <Style x:Key='ScrollButton' TargetType='RepeatButton'>
                            <Setter Property='Focusable' Value='False'/>
                            <Setter Property='Foreground' Value='{DynamicResource DafdefetScrollThumb}'/>
                            <Setter Property='Template'>
                                <Setter.Value>
                                    <ControlTemplate TargetType='RepeatButton'>
                                        <Border Background='Transparent'>
                                            <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
                                        </Border>
                                    </ControlTemplate>
                                </Setter.Value>
                            </Setter>
                        </Style>
                    </DockPanel.Resources>
                    <RepeatButton x:Name='Back' Style='{StaticResource ScrollButton}' DockPanel.Dock='Top' Width='13' Height='13'
                        Content='⌃' Command='{x:Static ScrollBar.LineUpCommand}'/>
                    <RepeatButton x:Name='Forward' Style='{StaticResource ScrollButton}' DockPanel.Dock='Bottom' Width='13' Height='13'
                        Content='⌄' Command='{x:Static ScrollBar.LineDownCommand}'/>
                    <Track x:Name='PART_Track' Orientation='{TemplateBinding Orientation}' IsDirectionReversed='True'>
                        <Track.DecreaseRepeatButton>
                            <RepeatButton x:Name='PageBack' Style='{StaticResource ScrollButton}' Command='{x:Static ScrollBar.PageUpCommand}'/>
                        </Track.DecreaseRepeatButton>
                        <Track.IncreaseRepeatButton>
                            <RepeatButton x:Name='PageForward' Style='{StaticResource ScrollButton}' Command='{x:Static ScrollBar.PageDownCommand}'/>
                        </Track.IncreaseRepeatButton>
                        <Track.Thumb>
                            <Thumb>
                                <Thumb.Template>
                                    <ControlTemplate TargetType='Thumb'>
                                        <Border x:Name='Grip' Margin='3,2' CornerRadius='3'
                                            Background='{DynamicResource DafdefetScrollThumb}' Opacity='.57'/>
                                        <ControlTemplate.Triggers>
                                            <Trigger Property='IsMouseOver' Value='True'>
                                                <Setter TargetName='Grip' Property='Opacity' Value='.85'/>
                                            </Trigger>
                                            <Trigger Property='IsDragging' Value='True'>
                                                <Setter TargetName='Grip' Property='Opacity' Value='1'/>
                                            </Trigger>
                                        </ControlTemplate.Triggers>
                                    </ControlTemplate>
                                </Thumb.Template>
                            </Thumb>
                        </Track.Thumb>
                    </Track>
                </DockPanel>
                <ControlTemplate.Triggers>
                    <Trigger Property='Orientation' Value='Horizontal'>
                        <Setter TargetName='PART_Track' Property='IsDirectionReversed' Value='False'/>
                        <Setter TargetName='Back' Property='DockPanel.Dock' Value='Left'/>
                        <Setter TargetName='Back' Property='Command' Value='{x:Static ScrollBar.LineLeftCommand}'/>
                        <Setter TargetName='Back' Property='Content' Value='‹'/>
                        <Setter TargetName='Forward' Property='DockPanel.Dock' Value='Right'/>
                        <Setter TargetName='Forward' Property='Command' Value='{x:Static ScrollBar.LineRightCommand}'/>
                        <Setter TargetName='Forward' Property='Content' Value='›'/>
                        <Setter TargetName='PageBack' Property='Command' Value='{x:Static ScrollBar.PageLeftCommand}'/>
                        <Setter TargetName='PageForward' Property='Command' Value='{x:Static ScrollBar.PageRightCommand}'/>
                    </Trigger>
                </ControlTemplate.Triggers>
            </ControlTemplate>");
            var style = new Style(typeof(ScrollBar));
            var dark = new Trigger { Property = UseDarkScrollBarProperty, Value = true };
            dark.Setters.Add(new Setter(Control.TemplateProperty, template));
            style.Triggers.Add(dark);
            return style;
        }
    }
}
