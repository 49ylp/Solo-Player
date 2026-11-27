using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Markup;
using Microsoft.Win32;
using SoloEditor.UI;

namespace SoloEditor
{
    public static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            string filePath = null;
            double startAt = 0.0;

            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--start-at" && i + 1 < args.Length)
                {
                    double.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out startAt);
                    i++;
                }
                else if (string.IsNullOrEmpty(filePath) && !args[i].StartsWith("--"))
                {
                    filePath = args[i];
                }
            }

            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                var dlg = new OpenFileDialog
                {
                    Title = "Open Video in Solo Editor",
                    Filter = "Media Files (*.mp4;*.mkv;*.avi;*.mov;*.webm;*.ts;*.flv)|*.mp4;*.mkv;*.avi;*.mov;*.webm;*.ts;*.flv|All Files (*.*)|*.*"
                };
                if (dlg.ShowDialog() == true)
                {
                    filePath = dlg.FileName;
                }
                else
                {
                    return;
                }
            }

            var app = new Application();
            ApplySoloGlassTheme(app);
            var win = new MainWindow(filePath, startAt);
            app.Run(win);
        }

        private static void ApplySoloGlassTheme(Application app)
        {
            const string themeXaml = @"
<ResourceDictionary xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
                    xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">

    <!-- ToolTip -->
    <Style TargetType=""ToolTip"">
        <Setter Property=""Background"" Value=""#E60D0F17""/>
        <Setter Property=""Foreground"" Value=""#F1F3F9""/>
        <Setter Property=""BorderBrush"" Value=""#8B5CF6""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""8,4""/>
        <Setter Property=""FontSize"" Value=""11""/>
    </Style>

    <!-- TextBox -->
    <Style TargetType=""TextBox"">
        <Setter Property=""Background"" Value=""#1D2235""/>
        <Setter Property=""Foreground"" Value=""#F1F3F9""/>
        <Setter Property=""CaretBrush"" Value=""#A78BFA""/>
        <Setter Property=""SelectionBrush"" Value=""#8B5CF6""/>
        <Setter Property=""BorderBrush"" Value=""#2A2F4A""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""TextBox"">
                    <Border x:Name=""bd"" Background=""{TemplateBinding Background}""
                            BorderBrush=""{TemplateBinding BorderBrush}""
                            BorderThickness=""{TemplateBinding BorderThickness}""
                            CornerRadius=""6"" Padding=""{TemplateBinding Padding}"">
                        <ScrollViewer x:Name=""PART_ContentHost"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsKeyboardFocused"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""#8B5CF6""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- TabItem -->
    <Style TargetType=""TabItem"">
        <Setter Property=""Foreground"" Value=""#94A3B8""/>
        <Setter Property=""FontSize"" Value=""11.5""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""TabItem"">
                    <Border x:Name=""bd"" Background=""Transparent"" CornerRadius=""6"" Padding=""10,5"" Margin=""2,2,2,4"">
                        <ContentPresenter ContentSource=""Header"" HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""#1D2235""/>
                            <Setter Property=""Foreground"" Value=""#F1F3F9""/>
                        </Trigger>
                        <Trigger Property=""IsSelected"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""#8B5CF6""/>
                            <Setter Property=""Foreground"" Value=""#FFFFFF""/>
                            <Setter Property=""FontWeight"" Value=""SemiBold""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- CheckBox -->
    <Style TargetType=""CheckBox"">
        <Setter Property=""Foreground"" Value=""#F1F3F9""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""CheckBox"">
                    <StackPanel Orientation=""Horizontal"" VerticalAlignment=""Center"">
                        <Border x:Name=""box"" Width=""16"" Height=""16"" CornerRadius=""4""
                                Background=""#1D2235"" BorderBrush=""#3B3F61"" BorderThickness=""1.2"" Margin=""0,0,7,0"">
                            <Path x:Name=""chk"" Data=""M3,8 L6.5,11.5 L13,4.5"" Stroke=""#FFFFFF""
                                  StrokeThickness=""2"" StrokeStartLineCap=""Round"" StrokeEndLineCap=""Round""
                                  Visibility=""Collapsed""/>
                        </Border>
                        <ContentPresenter VerticalAlignment=""Center""/>
                    </StackPanel>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsChecked"" Value=""True"">
                            <Setter TargetName=""box"" Property=""Background"" Value=""#8B5CF6""/>
                            <Setter TargetName=""box"" Property=""BorderBrush"" Value=""#A78BFA""/>
                            <Setter TargetName=""chk"" Property=""Visibility"" Value=""Visible""/>
                        </Trigger>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""box"" Property=""BorderBrush"" Value=""#A78BFA""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- Slider (uosc sleek violet bar + glow thumb) -->
    <Style TargetType=""Slider"">
        <Setter Property=""Height"" Value=""20""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Slider"">
                    <Grid VerticalAlignment=""Center"">
                        <Border Height=""4"" CornerRadius=""2"" Background=""#23283F""/>
                        <Track x:Name=""PART_Track"">
                            <Track.DecreaseRepeatButton>
                                <RepeatButton Command=""Slider.DecreaseLarge"" Focusable=""False"">
                                    <RepeatButton.Template>
                                        <ControlTemplate TargetType=""RepeatButton"">
                                            <Border Height=""4"" CornerRadius=""2"" Background=""#8B5CF6""/>
                                        </ControlTemplate>
                                    </RepeatButton.Template>
                                </RepeatButton>
                            </Track.DecreaseRepeatButton>
                            <Track.IncreaseRepeatButton>
                                <RepeatButton Command=""Slider.IncreaseLarge"" Focusable=""False"">
                                    <RepeatButton.Template>
                                        <ControlTemplate TargetType=""RepeatButton"">
                                            <Border Height=""4"" Background=""Transparent""/>
                                        </ControlTemplate>
                                    </RepeatButton.Template>
                                </RepeatButton>
                            </Track.IncreaseRepeatButton>
                            <Track.Thumb>
                                <Thumb>
                                    <Thumb.Template>
                                        <ControlTemplate TargetType=""Thumb"">
                                            <Ellipse x:Name=""dot"" Width=""12"" Height=""12"" Fill=""#F1F3F9"" Stroke=""#8B5CF6"" StrokeThickness=""2""/>
                                            <ControlTemplate.Triggers>
                                                <Trigger Property=""IsMouseOver"" Value=""True"">
                                                    <Setter TargetName=""dot"" Property=""Width"" Value=""14""/>
                                                    <Setter TargetName=""dot"" Property=""Height"" Value=""14""/>
                                                    <Setter TargetName=""dot"" Property=""Fill"" Value=""#A78BFA""/>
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

    <!-- ListBox & ListBoxItem -->
    <Style TargetType=""ListBox"">
        <Setter Property=""Background"" Value=""#10131F""/>
        <Setter Property=""Foreground"" Value=""#F1F3F9""/>
        <Setter Property=""BorderBrush"" Value=""#23263A""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""3""/>
    </Style>
    <Style TargetType=""ListBoxItem"">
        <Setter Property=""Padding"" Value=""7,4""/>
        <Setter Property=""Margin"" Value=""0,1""/>
        <Setter Property=""Foreground"" Value=""#F1F3F9""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ListBoxItem"">
                    <Border x:Name=""bd"" Background=""Transparent"" CornerRadius=""5"" Padding=""{TemplateBinding Padding}"">
                        <ContentPresenter/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""#1E2338""/>
                        </Trigger>
                        <Trigger Property=""IsSelected"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""#352861""/>
                            <Setter Property=""Foreground"" Value=""#FFFFFF""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- ComboBox & ComboBoxItem -->
    <Style TargetType=""ComboBoxItem"">
        <Setter Property=""Foreground"" Value=""#F1F3F9""/>
        <Setter Property=""Background"" Value=""Transparent""/>
        <Setter Property=""Padding"" Value=""8,5""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ComboBoxItem"">
                    <Border x:Name=""bd"" Background=""{TemplateBinding Background}"" CornerRadius=""5"" Padding=""{TemplateBinding Padding}"" Margin=""2,1"">
                        <ContentPresenter/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsHighlighted"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""#8B5CF6""/>
                            <Setter Property=""Foreground"" Value=""#FFFFFF""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>
    <Style TargetType=""ComboBox"">
        <Setter Property=""Foreground"" Value=""#F1F3F9""/>
        <Setter Property=""Background"" Value=""#1D2235""/>
        <Setter Property=""BorderBrush"" Value=""#2F3654""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ComboBox"">
                    <Grid>
                        <ToggleButton x:Name=""toggle"" IsChecked=""{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}""
                                      Focusable=""False"" ClickMode=""Press"">
                            <ToggleButton.Template>
                                <ControlTemplate TargetType=""ToggleButton"">
                                    <Border x:Name=""bd"" Background=""#1D2235"" BorderBrush=""#2F3654"" BorderThickness=""1"" CornerRadius=""6"" Padding=""8,4"">
                                        <Grid>
                                            <Grid.ColumnDefinitions>
                                                <ColumnDefinition Width=""*""/>
                                                <ColumnDefinition Width=""18""/>
                                            </Grid.ColumnDefinitions>
                                            <Path Grid.Column=""1"" Data=""M4,6 L8,10 L12,6"" Stroke=""#94A3B8"" StrokeThickness=""1.6""
                                                  HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                                        </Grid>
                                    </Border>
                                    <ControlTemplate.Triggers>
                                        <Trigger Property=""IsMouseOver"" Value=""True"">
                                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""#8B5CF6""/>
                                        </Trigger>
                                    </ControlTemplate.Triggers>
                                </ControlTemplate>
                            </ToggleButton.Template>
                        </ToggleButton>
                        <ContentPresenter IsHitTestVisible=""False"" Content=""{TemplateBinding SelectionBoxItem}""
                                          ContentTemplate=""{TemplateBinding SelectionBoxItemTemplate}""
                                          Margin=""9,4,24,4"" VerticalAlignment=""Center"" HorizontalAlignment=""Left""/>
                        <Popup x:Name=""PART_Popup"" Placement=""Bottom"" IsOpen=""{TemplateBinding IsDropDownOpen}""
                               AllowsTransparency=""True"" Focusable=""False"" PopupAnimation=""Fade"">
                            <Border MinWidth=""{TemplateBinding ActualWidth}"" MaxHeight=""240"" Margin=""0,3,0,0""
                                    Background=""#141724"" BorderBrush=""#8B5CF6"" BorderThickness=""1"" CornerRadius=""8"" Padding=""3"">
                                <ScrollViewer VerticalScrollBarVisibility=""Auto"">
                                    <ItemsPresenter/>
                                </ScrollViewer>
                            </Border>
                        </Popup>
                    </Grid>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- ProgressBar -->
    <Style TargetType=""ProgressBar"">
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ProgressBar"">
                    <Grid>
                        <Border x:Name=""PART_Track"" Background=""#1D2235"" CornerRadius=""6"" BorderBrush=""#2A2F4A"" BorderThickness=""1""/>
                        <Border x:Name=""PART_Indicator"" HorizontalAlignment=""Left"" CornerRadius=""6"" Background=""#8B5CF6""/>
                    </Grid>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- Minimal uosc-style ScrollBar -->
    <Style TargetType=""ScrollBar"">
        <Setter Property=""Width"" Value=""7""/>
        <Setter Property=""MinWidth"" Value=""7""/>
        <Setter Property=""Background"" Value=""Transparent""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ScrollBar"">
                    <Track x:Name=""PART_Track"" IsDirectionReversed=""True"">
                        <Track.Thumb>
                            <Thumb>
                                <Thumb.Template>
                                    <ControlTemplate TargetType=""Thumb"">
                                        <Border x:Name=""tb"" Background=""#2E3554"" CornerRadius=""3"" Margin=""1""/>
                                        <ControlTemplate.Triggers>
                                            <Trigger Property=""IsMouseOver"" Value=""True"">
                                                <Setter TargetName=""tb"" Property=""Background"" Value=""#8B5CF6""/>
                                            </Trigger>
                                        </ControlTemplate.Triggers>
                                    </ControlTemplate>
                                </Thumb.Template>
                            </Thumb>
                        </Track.Thumb>
                    </Track>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>
</ResourceDictionary>";

            var dict = (ResourceDictionary)XamlReader.Parse(themeXaml);
            app.Resources.MergedDictionaries.Add(dict);
        }
    }
}
