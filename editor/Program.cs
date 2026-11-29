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
        <Setter Property=""Background"" Value=""{DynamicResource BgHeaderBrush}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource TextPrimaryBrush}""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource AccentBrush}""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""8,4""/>
        <Setter Property=""FontSize"" Value=""11""/>
    </Style>

    <!-- ContextMenu & MenuItem -->
    <Style TargetType=""ContextMenu"">
        <Setter Property=""Background"" Value=""{DynamicResource BgPanelBrush}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource TextPrimaryBrush}""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource AccentBrush}""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""4""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ContextMenu"">
                    <Border Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}""
                            BorderThickness=""1"" CornerRadius=""8"" Padding=""4"">
                        <StackPanel IsItemsHost=""True"" KeyboardNavigation.DirectionalNavigation=""Cycle""/>
                    </Border>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>
    <Style TargetType=""Separator"">
        <Setter Property=""Height"" Value=""1""/>
        <Setter Property=""Margin"" Value=""4,4""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Separator"">
                    <Border Background=""{DynamicResource BorderBrushRes}"" Height=""1""/>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>
    <Style TargetType=""MenuItem"">
        <Setter Property=""Foreground"" Value=""{DynamicResource TextPrimaryBrush}""/>
        <Setter Property=""FontSize"" Value=""11.5""/>
        <Setter Property=""Padding"" Value=""10,6""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""MenuItem"">
                    <Border x:Name=""bd"" Background=""Transparent"" CornerRadius=""5"" Padding=""{TemplateBinding Padding}"">
                        <ContentPresenter ContentSource=""Header"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsHighlighted"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource AccentBrush}""/>
                            <Setter Property=""Foreground"" Value=""#FFFFFF""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- TextBox -->
    <Style TargetType=""TextBox"">
        <Setter Property=""Background"" Value=""{DynamicResource BgInputBrush}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource TextPrimaryBrush}""/>
        <Setter Property=""CaretBrush"" Value=""{DynamicResource AccentLightBrush}""/>
        <Setter Property=""SelectionBrush"" Value=""{DynamicResource AccentBrush}""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource BorderBrushRes}""/>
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
                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource AccentBrush}""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style x:Key=""ToolTabsStyle"" TargetType=""TabControl"">
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""TabControl"">
                    <DockPanel KeyboardNavigation.TabNavigation=""Local"">
                        <Border DockPanel.Dock=""Top"" Padding=""8,5,8,8""
                                BorderBrush=""{DynamicResource BorderBrushRes}"" BorderThickness=""0,0,0,1"">
                            <UniformGrid Columns=""4"" IsItemsHost=""True"" KeyboardNavigation.TabNavigation=""Once""/>
                        </Border>
                        <ContentPresenter x:Name=""PART_SelectedContentHost"" ContentSource=""SelectedContent""/>
                    </DockPanel>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- TabItem -->
    <Style TargetType=""TabItem"">
        <Setter Property=""Foreground"" Value=""{DynamicResource TextMutedBrush}""/>
        <Setter Property=""FontSize"" Value=""11.5""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""TabItem"">
                    <Border x:Name=""bd"" Background=""Transparent"" CornerRadius=""8"" Padding=""5,7"" Margin=""2,3,2,1"">
                        <ContentPresenter ContentSource=""Header"" HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource BgInputBrush}""/>
                            <Setter Property=""Foreground"" Value=""{DynamicResource TextPrimaryBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsSelected"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource SelectedToolBrush}""/>
                            <Setter Property=""Foreground"" Value=""{DynamicResource AccentLightBrush}""/>
                            <Setter Property=""FontWeight"" Value=""SemiBold""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- CheckBox -->
    <Style TargetType=""CheckBox"">
        <Setter Property=""Foreground"" Value=""{DynamicResource TextPrimaryBrush}""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""CheckBox"">
                    <StackPanel Orientation=""Horizontal"" VerticalAlignment=""Center"">
                        <Border x:Name=""box"" Width=""16"" Height=""16"" CornerRadius=""4""
                                Background=""{DynamicResource BgInputBrush}"" BorderBrush=""{DynamicResource BorderGlowBrush}"" BorderThickness=""1.2"" Margin=""0,0,7,0"">
                            <Path x:Name=""chk"" Data=""M3,8 L6.5,11.5 L13,4.5"" Stroke=""#FFFFFF""
                                  StrokeThickness=""2"" StrokeStartLineCap=""Round"" StrokeEndLineCap=""Round""
                                  Visibility=""Collapsed""/>
                        </Border>
                        <ContentPresenter VerticalAlignment=""Center""/>
                    </StackPanel>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsChecked"" Value=""True"">
                            <Setter TargetName=""box"" Property=""Background"" Value=""{DynamicResource AccentBrush}""/>
                            <Setter TargetName=""box"" Property=""BorderBrush"" Value=""{DynamicResource AccentLightBrush}""/>
                            <Setter TargetName=""chk"" Property=""Visibility"" Value=""Visible""/>
                        </Trigger>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""box"" Property=""BorderBrush"" Value=""{DynamicResource AccentLightBrush}""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- Slider -->
    <Style TargetType=""Slider"">
        <Setter Property=""Height"" Value=""20""/>
        <Setter Property=""Cursor"" Value=""Hand""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""Slider"">
                    <Grid VerticalAlignment=""Center"">
                        <Border Height=""4"" CornerRadius=""2"" Background=""{DynamicResource BgInputBrush}""/>
                        <Track x:Name=""PART_Track"">
                            <Track.DecreaseRepeatButton>
                                <RepeatButton Command=""Slider.DecreaseLarge"" Focusable=""False"">
                                    <RepeatButton.Template>
                                        <ControlTemplate TargetType=""RepeatButton"">
                                            <Border Height=""4"" CornerRadius=""2"" Background=""{DynamicResource AccentBrush}""/>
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
                                            <Ellipse x:Name=""dot"" Width=""12"" Height=""12"" Fill=""{DynamicResource TextPrimaryBrush}""
                                                     Stroke=""{DynamicResource AccentBrush}"" StrokeThickness=""2""/>
                                            <ControlTemplate.Triggers>
                                                <Trigger Property=""IsMouseOver"" Value=""True"">
                                                    <Setter TargetName=""dot"" Property=""Width"" Value=""14""/>
                                                    <Setter TargetName=""dot"" Property=""Height"" Value=""14""/>
                                                    <Setter TargetName=""dot"" Property=""Fill"" Value=""{DynamicResource AccentLightBrush}""/>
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
        <Setter Property=""Background"" Value=""{DynamicResource BgHeaderBrush}""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource TextPrimaryBrush}""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource BorderBrushRes}""/>
        <Setter Property=""BorderThickness"" Value=""1""/>
        <Setter Property=""Padding"" Value=""3""/>
    </Style>
    <Style TargetType=""ListBoxItem"">
        <Setter Property=""Padding"" Value=""7,4""/>
        <Setter Property=""Margin"" Value=""0,1""/>
        <Setter Property=""Foreground"" Value=""{DynamicResource TextPrimaryBrush}""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ListBoxItem"">
                    <Border x:Name=""bd"" Background=""Transparent"" CornerRadius=""5"" Padding=""{TemplateBinding Padding}"">
                        <ContentPresenter HorizontalAlignment=""{TemplateBinding HorizontalContentAlignment}""/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource BgHoverBrush}""/>
                        </Trigger>
                        <Trigger Property=""IsSelected"" Value=""True"">
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource AccentBrush}""/>
                            <Setter Property=""Foreground"" Value=""#FFFFFF""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <!-- ComboBox & ComboBoxItem -->
    <Style TargetType=""ComboBoxItem"">
        <Setter Property=""Foreground"" Value=""{DynamicResource TextPrimaryBrush}""/>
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
                            <Setter TargetName=""bd"" Property=""Background"" Value=""{DynamicResource AccentBrush}""/>
                            <Setter Property=""Foreground"" Value=""#FFFFFF""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>
    <Style TargetType=""ComboBox"">
        <Setter Property=""Foreground"" Value=""{DynamicResource TextPrimaryBrush}""/>
        <Setter Property=""Background"" Value=""{DynamicResource BgInputBrush}""/>
        <Setter Property=""BorderBrush"" Value=""{DynamicResource BorderGlowBrush}""/>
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
                                    <Border x:Name=""bd"" Background=""{DynamicResource BgInputBrush}"" BorderBrush=""{DynamicResource BorderGlowBrush}"" BorderThickness=""1"" CornerRadius=""6"" Padding=""8,4"">
                                        <Grid>
                                            <Grid.ColumnDefinitions>
                                                <ColumnDefinition Width=""*""/>
                                                <ColumnDefinition Width=""18""/>
                                            </Grid.ColumnDefinitions>
                                            <Path Grid.Column=""1"" Data=""M4,6 L8,10 L12,6"" Stroke=""{DynamicResource TextMutedBrush}"" StrokeThickness=""1.6""
                                                  HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                                        </Grid>
                                    </Border>
                                    <ControlTemplate.Triggers>
                                        <Trigger Property=""IsMouseOver"" Value=""True"">
                                            <Setter TargetName=""bd"" Property=""BorderBrush"" Value=""{DynamicResource AccentBrush}""/>
                                        </Trigger>
                                    </ControlTemplate.Triggers>
                                </ControlTemplate>
                            </ToggleButton.Template>
                        </ToggleButton>
                        <ContentPresenter x:Name=""SelectionDisplay"" IsHitTestVisible=""False"" Content=""{TemplateBinding SelectionBoxItem}""
                                          ContentTemplate=""{TemplateBinding SelectionBoxItemTemplate}""
                                          Margin=""9,4,24,4"" VerticalAlignment=""Center"" HorizontalAlignment=""Left""/>
                        <TextBox x:Name=""PART_EditableTextBox"" Margin=""3,1,24,1"" Padding=""6,3""
                                 BorderThickness=""0"" Background=""Transparent"" Visibility=""Hidden""/>
                        <Popup x:Name=""PART_Popup"" Placement=""Bottom"" IsOpen=""{TemplateBinding IsDropDownOpen}""
                               AllowsTransparency=""True"" Focusable=""False"" PopupAnimation=""Fade"">
                            <Border MinWidth=""{TemplateBinding ActualWidth}"" MaxHeight=""240"" Margin=""0,3,0,0""
                                    Background=""{DynamicResource BgPanelBrush}"" BorderBrush=""{DynamicResource AccentBrush}"" BorderThickness=""1"" CornerRadius=""8"" Padding=""3"">
                                <ScrollViewer VerticalScrollBarVisibility=""Auto"">
                                    <ItemsPresenter/>
                                </ScrollViewer>
                            </Border>
                        </Popup>
                    </Grid>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsEditable"" Value=""True"">
                            <Setter TargetName=""SelectionDisplay"" Property=""Visibility"" Value=""Hidden""/>
                            <Setter TargetName=""PART_EditableTextBox"" Property=""Visibility"" Value=""Visible""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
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
                        <Border x:Name=""PART_Track"" Background=""{DynamicResource BgInputBrush}"" CornerRadius=""6"" BorderBrush=""{DynamicResource BorderBrushRes}"" BorderThickness=""1""/>
                        <Border x:Name=""PART_Indicator"" HorizontalAlignment=""Left"" CornerRadius=""6"" Background=""{DynamicResource AccentBrush}""/>
                    </Grid>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <Style TargetType=""ScrollBar"">
        <Setter Property=""Width"" Value=""10""/>
        <Setter Property=""Background"" Value=""Transparent""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ScrollBar"">
                    <Grid Background=""Transparent"">
                        <Track x:Name=""PART_Track"" Orientation=""{TemplateBinding Orientation}"" IsDirectionReversed=""True"">
                            <Track.Thumb>
                                <Thumb>
                                    <Thumb.Template>
                                        <ControlTemplate TargetType=""Thumb"">
                                            <Border x:Name=""thumb"" Background=""{DynamicResource BorderGlowBrush}"" CornerRadius=""4"" Margin=""2,1""/>
                                            <ControlTemplate.Triggers>
                                                <Trigger Property=""IsMouseOver"" Value=""True"">
                                                    <Setter TargetName=""thumb"" Property=""Background"" Value=""{DynamicResource AccentBrush}""/>
                                                </Trigger>
                                                <Trigger Property=""IsDragging"" Value=""True"">
                                                    <Setter TargetName=""thumb"" Property=""Background"" Value=""{DynamicResource AccentLightBrush}""/>
                                                </Trigger>
                                            </ControlTemplate.Triggers>
                                        </ControlTemplate>
                                    </Thumb.Template>
                                </Thumb>
                            </Track.Thumb>
                        </Track>
                    </Grid>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""Orientation"" Value=""Horizontal"">
                            <Setter TargetName=""PART_Track"" Property=""IsDirectionReversed"" Value=""False""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
        <Style.Triggers>
            <Trigger Property=""Orientation"" Value=""Horizontal"">
                <Setter Property=""Width"" Value=""Auto""/>
                <Setter Property=""Height"" Value=""10""/>
            </Trigger>
        </Style.Triggers>
    </Style>
</ResourceDictionary>";

            var dict = (ResourceDictionary)XamlReader.Parse(themeXaml);
            app.Resources.MergedDictionaries.Add(dict);
            DarkTheme.RegisterResources();
            app.Resources["SelectedToolBrush"] = DarkTheme.BrushFrom("#263B53");
        }
    }
}
