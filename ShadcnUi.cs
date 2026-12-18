using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfBorder = System.Windows.Controls.Border;

namespace LiteWall
{
    /// <summary>
    /// shadcn/ui Zinc Dark + Violet design system tokens, embedded DM Sans font loader,
    /// embedded site screenshot loader, and custom dark WPF control templates.
    /// </summary>
    public static class ShadcnUi
    {
        // shadcn Zinc Dark + LiteWall Violet static token identities (mapped dynamically via Application.Resources for live Glass <-> Solid switching)
        public static readonly SolidColorBrush Bg = Hex("#09090B");            // zinc-950
        public static readonly SolidColorBrush Sidebar = Hex("#0C0C0F");       // sidebar surface
        public static readonly SolidColorBrush Card = Hex("#121216");          // card surface
        public static readonly SolidColorBrush Elevated = Hex("#18181B");      // zinc-900 / frosted chip
        public static readonly SolidColorBrush MutedBg = Hex("#1F1F23");       // muted chip/hover
        public static readonly SolidColorBrush Border = Hex("#27272A");        // zinc-800 / hairline
        public static readonly SolidColorBrush BorderHover = Hex("#3F3F46");   // zinc-700

        public static readonly SolidColorBrush TextPrimary = Hex("#FAFAFA");   // zinc-50
        public static readonly SolidColorBrush TextSecondary = Hex("#A1A1AA"); // zinc-400
        public static readonly SolidColorBrush TextMuted = Hex("#71717A");     // zinc-500

        public static readonly SolidColorBrush Accent = Hex("#8B5CF6");        // violet-500 (Solid) / platinum white (Glass)
        public static readonly SolidColorBrush AccentDark = Hex("#7C3AED");    // violet-600 (Solid) / frosted white glass (Glass)
        public static readonly SolidColorBrush AccentHover = Hex("#9D6BFF");
        public static readonly SolidColorBrush AccentSoft = Hex("#221938");    // violet tint (Solid) / subtle frosted glass (Glass)
        public static readonly SolidColorBrush AccentBorder = Hex("#4C3285");  // violet border (Solid) / hairline glass (Glass)

        public static readonly SolidColorBrush Success = Hex("#22C55E");
        public static readonly SolidColorBrush SuccessSoft = Hex("#132A1C");
        public static readonly SolidColorBrush Warning = Hex("#F59E0B");
        public static readonly SolidColorBrush Destructive = Hex("#EF4444");
        public static readonly SolidColorBrush DestructiveSoft = Hex("#2A1315");
        public static readonly SolidColorBrush DestructiveText = Hex("#FCA5A5");

        private static FontFamily _dmSansFamily;
        private static ImageBrush _glassNoiseBrush;
        private static readonly Dictionary<string, BitmapImage> _embeddedImages =
            new Dictionary<string, BitmapImage>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Generates a lightweight cached 128x128 monochrome frosted-glass micro-grain tile brush (15% opacity).
        /// </summary>
        public static ImageBrush GetGlassNoiseBrush()
        {
            if (_glassNoiseBrush != null) return _glassNoiseBrush;
            try
            {
                const int size = 128;
                var wb = new WriteableBitmap(size, size, 96, 96, PixelFormats.Bgra32, null);
                var pixels = new byte[size * size * 4];
                var rng = new Random(1337);
                for (int i = 0; i < pixels.Length; i += 4)
                {
                    byte lum = (byte)(rng.Next(0, 2) == 0 ? rng.Next(185, 255) : rng.Next(0, 60));
                    byte alpha = (byte)rng.Next(18, 62); // subtle grain variation
                    pixels[i] = lum;
                    pixels[i + 1] = lum;
                    pixels[i + 2] = lum;
                    pixels[i + 3] = alpha;
                }
                wb.WritePixels(new Int32Rect(0, 0, size, size), pixels, size * 4, 0);
                wb.Freeze();

                var brush = new ImageBrush(wb)
                {
                    TileMode = TileMode.Tile,
                    Viewport = new Rect(0, 0, size, size),
                    ViewportUnits = BrushMappingMode.Absolute,
                    Stretch = Stretch.None,
                    Opacity = 0.15
                };
                brush.Freeze();
                _glassNoiseBrush = brush;
                return _glassNoiseBrush;
            }
            catch
            {
                return null;
            }
        }

        public static SolidColorBrush Hex(string hex)
        {
            var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            b.Freeze();
            return b;
        }

        private static Color ParseColor(string hex)
        {
            return (Color)ColorConverter.ConvertFromString(hex);
        }

        public static string GetDynamicResourceKey(Brush b)
        {
            if (b == null) return null;
            if (ReferenceEquals(b, Accent)) return "ThemeAccent";
            if (ReferenceEquals(b, AccentDark)) return "ThemeAccentDark";
            if (ReferenceEquals(b, AccentHover)) return "ThemeAccentHover";
            if (ReferenceEquals(b, AccentSoft)) return "ThemeAccentSoft";
            if (ReferenceEquals(b, AccentBorder)) return "ThemeAccentBorder";
            if (ReferenceEquals(b, Elevated)) return "ThemeElevated";
            if (ReferenceEquals(b, MutedBg)) return "ThemeMutedBg";
            if (ReferenceEquals(b, Border)) return "ThemeBorder";
            if (ReferenceEquals(b, BorderHover)) return "ThemeBorderHover";
            if (ReferenceEquals(b, TextSecondary)) return "ThemeTextSecondary";
            if (ReferenceEquals(b, TextMuted)) return "ThemeTextMuted";
            if (ReferenceEquals(b, SuccessSoft)) return "ThemeSuccessSoft";
            if (ReferenceEquals(b, DestructiveSoft)) return "ThemeDestructiveSoft";
            return null;
        }

        public static void BindBrush(FrameworkElement fe, DependencyProperty dp, Brush b)
        {
            if (fe == null || dp == null) return;
            string key = GetDynamicResourceKey(b);
            if (key != null)
                fe.SetResourceReference(dp, key);
            else
                fe.SetValue(dp, b);
        }

        public static Brush ResolveBrush(Brush b)
        {
            string key = GetDynamicResourceKey(b);
            if (key != null && Application.Current != null && Application.Current.Resources.Contains(key))
            {
                var found = Application.Current.Resources[key] as Brush;
                if (found != null) return found;
            }
            return b;
        }

        /// <summary>
        /// Extracts bundled DM Sans TTF weights to %AppData%\LiteWall\fonts once and returns the FontFamily.
        /// </summary>
        public static FontFamily GetAppFontFamily()
        {
            if (_dmSansFamily != null) return _dmSansFamily;

            try
            {
                string fontsDir = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "LiteWall", "fonts");
                Directory.CreateDirectory(fontsDir);

                var asm = Assembly.GetExecutingAssembly();
                string[] fontNames =
                {
                    "DMSans-Regular.ttf",
                    "DMSans-Medium.ttf",
                    "DMSans-SemiBold.ttf",
                    "DMSans-Bold.ttf"
                };

                bool anyExtracted = false;
                foreach (var fname in fontNames)
                {
                    string outPath = System.IO.Path.Combine(fontsDir, fname);
                    if (!File.Exists(outPath))
                    {
                        using (var stream = asm.GetManifestResourceStream(fname))
                        {
                            if (stream != null)
                            {
                                using (var fs = File.Create(outPath))
                                    stream.CopyTo(fs);
                                anyExtracted = true;
                            }
                        }
                    }
                    else
                    {
                        anyExtracted = true;
                    }
                }

                if (anyExtracted)
                {
                    var uri = new Uri(fontsDir.TrimEnd('\\') + "\\", UriKind.Absolute);
                    _dmSansFamily = new FontFamily(uri, "./#DM Sans");
                    return _dmSansFamily;
                }
            }
            catch { }

            _dmSansFamily = new FontFamily("DM Sans, Segoe UI");
            return _dmSansFamily;
        }

        public static BitmapImage LoadEmbeddedImage(string resourceName)
        {
            if (string.IsNullOrEmpty(resourceName)) return null;
            BitmapImage cached;
            if (_embeddedImages.TryGetValue(resourceName, out cached))
                return cached;

            try
            {
                var asm = Assembly.GetExecutingAssembly();
                using (var stream = asm.GetManifestResourceStream(resourceName))
                {
                    if (stream == null) return null;
                    var ms = new MemoryStream();
                    stream.CopyTo(ms);
                    ms.Position = 0;

                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                    bmp.Freeze();
                    _embeddedImages[resourceName] = bmp;
                    return bmp;
                }
            }
            catch
            {
                return null;
            }
        }

        public static Button CreateButton(
            string text,
            string lucideIcon,
            Brush bg,
            Brush fg,
            Brush hoverBg,
            Brush borderBrush = null,
            double height = 36,
            double radius = 8,
            double iconSize = 15)
        {
            var stack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            if (!string.IsNullOrEmpty(lucideIcon))
            {
                var ico = LucideIcons.Create(lucideIcon, iconSize, ResolveBrush(fg));
                if (!string.IsNullOrEmpty(text))
                    ((FrameworkElement)ico).Margin = new Thickness(0, 0, 7, 0);
                stack.Children.Add(ico);
            }

            if (!string.IsNullOrEmpty(text))
            {
                var tb = new TextBlock
                {
                    Text = text,
                    FontSize = 12.5,
                    FontWeight = FontWeights.Medium,
                    VerticalAlignment = VerticalAlignment.Center
                };
                BindBrush(tb, TextBlock.ForegroundProperty, fg);
                stack.Children.Add(tb);
            }

            var btn = new Button
            {
                Content = stack,
                Height = height,
                BorderThickness = new Thickness(borderBrush != null ? 1 : 0),
                Padding = new Thickness(14, 0, 14, 0),
                Cursor = Cursors.Hand
            };
            BindBrush(btn, Control.BackgroundProperty, bg);
            BindBrush(btn, Control.ForegroundProperty, fg);
            BindBrush(btn, Control.BorderBrushProperty, borderBrush ?? Brushes.Transparent);
            btn.Template = BuildButtonTemplate(radius, hoverBg);
            return btn;
        }

        public static Button CreateIconOnlyButton(
            string lucideIcon,
            Brush bg,
            Brush fg,
            Brush hoverBg,
            Brush borderBrush,
            double size = 36,
            double radius = 8,
            double iconSize = 16,
            bool filled = false)
        {
            var btn = new Button
            {
                Content = LucideIcons.Create(lucideIcon, iconSize, ResolveBrush(fg), filled),
                Width = size,
                Height = size,
                BorderThickness = new Thickness(borderBrush != null ? 1 : 0),
                Cursor = Cursors.Hand
            };
            BindBrush(btn, Control.BackgroundProperty, bg);
            BindBrush(btn, Control.ForegroundProperty, fg);
            BindBrush(btn, Control.BorderBrushProperty, borderBrush ?? Brushes.Transparent);
            btn.Template = BuildButtonTemplate(radius, hoverBg);
            return btn;
        }

        public static ControlTemplate BuildButtonTemplate(double radius, Brush hoverBg)
        {
            var template = new ControlTemplate(typeof(Button));
            var bd = new FrameworkElementFactory(typeof(WpfBorder), "bd");
            bd.SetValue(WpfBorder.CornerRadiusProperty, new CornerRadius(radius));
            bd.SetValue(WpfBorder.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            bd.SetValue(WpfBorder.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
            bd.SetValue(WpfBorder.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
            bd.SetValue(WpfBorder.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));

            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, new TemplateBindingExtension(Button.HorizontalContentAlignmentProperty));
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);

            template.VisualTree = bd;

            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            string hoverKey = GetDynamicResourceKey(hoverBg);
            if (hoverKey != null)
                hover.Setters.Add(new Setter(WpfBorder.BackgroundProperty, new DynamicResourceExtension(hoverKey), "bd"));
            else
                hover.Setters.Add(new Setter(WpfBorder.BackgroundProperty, hoverBg, "bd"));
            template.Triggers.Add(hover);

            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45, "bd"));
            template.Triggers.Add(disabled);

            return template;
        }

        /// <summary>
        /// Creates a shadcn/ui pill Switch toggle (replaces native WPF checkboxes).
        /// </summary>
        public static CheckBox CreateSwitch(bool initialChecked = false)
        {
            var template = new ControlTemplate(typeof(CheckBox));

            var track = new FrameworkElementFactory(typeof(WpfBorder), "track");
            track.SetValue(WpfBorder.WidthProperty, 40.0);
            track.SetValue(WpfBorder.HeightProperty, 22.0);
            track.SetValue(WpfBorder.CornerRadiusProperty, new CornerRadius(11));
            track.SetValue(WpfBorder.BackgroundProperty, new DynamicResourceExtension("ThemeBorder"));
            track.SetValue(WpfBorder.BorderBrushProperty, new DynamicResourceExtension("ThemeBorderHover"));
            track.SetValue(WpfBorder.BorderThicknessProperty, new Thickness(1));
            track.SetValue(WpfBorder.PaddingProperty, new Thickness(2));

            var thumb = new FrameworkElementFactory(typeof(WpfBorder), "thumb");
            thumb.SetValue(WpfBorder.WidthProperty, 16.0);
            thumb.SetValue(WpfBorder.HeightProperty, 16.0);
            thumb.SetValue(WpfBorder.CornerRadiusProperty, new CornerRadius(8));
            thumb.SetValue(WpfBorder.BackgroundProperty, TextPrimary);
            thumb.SetValue(WpfBorder.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            thumb.SetValue(WpfBorder.VerticalAlignmentProperty, VerticalAlignment.Center);

            track.AppendChild(thumb);
            template.VisualTree = track;

            var checkedTrigger = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
            checkedTrigger.Setters.Add(new Setter(WpfBorder.BackgroundProperty, new DynamicResourceExtension("ThemeAccent"), "track"));
            checkedTrigger.Setters.Add(new Setter(WpfBorder.BorderBrushProperty, new DynamicResourceExtension("ThemeAccent"), "track"));
            checkedTrigger.Setters.Add(new Setter(WpfBorder.HorizontalAlignmentProperty, HorizontalAlignment.Right, "thumb"));
            template.Triggers.Add(checkedTrigger);

            var disabledTrigger = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabledTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45, "track"));
            template.Triggers.Add(disabledTrigger);

            return new CheckBox
            {
                IsChecked = initialChecked,
                Template = template,
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        /// <summary>
        /// Creates a shadcn/ui dark Select (ComboBox) with custom dark trigger and dark dropdown menu.
        /// </summary>
        public static ComboBox CreateSelect(string[] items, double height = 36)
        {
            var cb = new ComboBox
            {
                Height = height,
                FontSize = 12.5,
                Foreground = TextPrimary,
                Background = Elevated,
                BorderBrush = Border,
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                VerticalContentAlignment = VerticalAlignment.Center
            };

            var itemStyle = new Style(typeof(ComboBoxItem));
            itemStyle.Setters.Add(new Setter(Control.ForegroundProperty, TextPrimary));
            itemStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            itemStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 7, 10, 7)));
            itemStyle.Setters.Add(new Setter(Control.FontSizeProperty, 12.5));
            itemStyle.Setters.Add(new Setter(Control.CursorProperty, Cursors.Hand));

            var itemTemplate = new ControlTemplate(typeof(ComboBoxItem));
            var itemBd = new FrameworkElementFactory(typeof(WpfBorder), "ibd");
            itemBd.SetValue(WpfBorder.CornerRadiusProperty, new CornerRadius(6));
            itemBd.SetValue(WpfBorder.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            itemBd.SetValue(WpfBorder.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            itemBd.SetValue(WpfBorder.MarginProperty, new Thickness(3, 1, 3, 1));
            var itemCp = new FrameworkElementFactory(typeof(ContentPresenter));
            itemBd.AppendChild(itemCp);
            itemTemplate.VisualTree = itemBd;

            var itemHover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            itemHover.Setters.Add(new Setter(WpfBorder.BackgroundProperty, new DynamicResourceExtension("ThemeMutedBg"), "ibd"));
            itemTemplate.Triggers.Add(itemHover);

            var itemSelected = new Trigger { Property = ComboBoxItem.IsSelectedProperty, Value = true };
            itemSelected.Setters.Add(new Setter(WpfBorder.BackgroundProperty, new DynamicResourceExtension("ThemeAccentSoft"), "ibd"));
            itemSelected.Setters.Add(new Setter(Control.ForegroundProperty, TextPrimary));
            itemTemplate.Triggers.Add(itemSelected);

            itemStyle.Setters.Add(new Setter(Control.TemplateProperty, itemTemplate));
            cb.ItemContainerStyle = itemStyle;

            var cbTemplate = new ControlTemplate(typeof(ComboBox));
            var rootGrid = new FrameworkElementFactory(typeof(Grid));

            var toggleBtn = new FrameworkElementFactory(typeof(ToggleButton), "toggleBtn");
            toggleBtn.SetValue(ToggleButton.FocusableProperty, false);
            toggleBtn.SetValue(ToggleButton.ClickModeProperty, ClickMode.Press);
            toggleBtn.SetBinding(ToggleButton.IsCheckedProperty, new System.Windows.Data.Binding("IsDropDownOpen")
            {
                Mode = System.Windows.Data.BindingMode.TwoWay,
                RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)
            });

            var toggleTemplate = new ControlTemplate(typeof(ToggleButton));
            var tBd = new FrameworkElementFactory(typeof(WpfBorder), "tbd");
            tBd.SetValue(WpfBorder.CornerRadiusProperty, new CornerRadius(8));
            tBd.SetValue(WpfBorder.BackgroundProperty, new DynamicResourceExtension("ThemeElevated"));
            tBd.SetValue(WpfBorder.BorderBrushProperty, new DynamicResourceExtension("ThemeBorder"));
            tBd.SetValue(WpfBorder.BorderThicknessProperty, new Thickness(1));
            var tGrid = new FrameworkElementFactory(typeof(Grid));
            var chev = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));
            chev.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M1,1 L5,5 L9,1"));
            chev.SetValue(System.Windows.Shapes.Path.StrokeProperty, TextSecondary);
            chev.SetValue(System.Windows.Shapes.Path.StrokeThicknessProperty, 1.6);
            chev.SetValue(System.Windows.Shapes.Path.StrokeStartLineCapProperty, PenLineCap.Round);
            chev.SetValue(System.Windows.Shapes.Path.StrokeEndLineCapProperty, PenLineCap.Round);
            chev.SetValue(System.Windows.Shapes.Path.HorizontalAlignmentProperty, HorizontalAlignment.Right);
            chev.SetValue(System.Windows.Shapes.Path.VerticalAlignmentProperty, VerticalAlignment.Center);
            chev.SetValue(System.Windows.Shapes.Path.MarginProperty, new Thickness(0, 0, 12, 0));
            tGrid.AppendChild(chev);
            tBd.AppendChild(tGrid);
            toggleTemplate.VisualTree = tBd;

            var tHover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            tHover.Setters.Add(new Setter(WpfBorder.BorderBrushProperty, new DynamicResourceExtension("ThemeBorderHover"), "tbd"));
            toggleTemplate.Triggers.Add(tHover);

            toggleBtn.SetValue(Control.TemplateProperty, toggleTemplate);
            rootGrid.AppendChild(toggleBtn);

            var contentSite = new FrameworkElementFactory(typeof(ContentPresenter), "ContentSite");
            contentSite.SetValue(ContentPresenter.IsHitTestVisibleProperty, false);
            contentSite.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(ComboBox.SelectionBoxItemProperty));
            contentSite.SetValue(ContentPresenter.ContentTemplateProperty, new TemplateBindingExtension(ComboBox.SelectionBoxItemTemplateProperty));
            contentSite.SetValue(ContentPresenter.MarginProperty, new Thickness(12, 0, 30, 0));
            contentSite.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            contentSite.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            rootGrid.AppendChild(contentSite);

            var popup = new FrameworkElementFactory(typeof(Popup), "Popup");
            popup.SetValue(Popup.PlacementProperty, PlacementMode.Bottom);
            popup.SetBinding(Popup.IsOpenProperty, new System.Windows.Data.Binding("IsDropDownOpen")
            {
                RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)
            });
            popup.SetValue(Popup.AllowsTransparencyProperty, true);
            popup.SetValue(Popup.FocusableProperty, false);
            popup.SetValue(Popup.PopupAnimationProperty, PopupAnimation.Fade);
            popup.SetValue(Popup.VerticalOffsetProperty, 4.0);

            var dropBd = new FrameworkElementFactory(typeof(WpfBorder));
            dropBd.SetValue(WpfBorder.BackgroundProperty, Hex("#EB11131C"));
            dropBd.SetValue(WpfBorder.BorderBrushProperty, new DynamicResourceExtension("ThemeBorder"));
            dropBd.SetValue(WpfBorder.BorderThicknessProperty, new Thickness(1));
            dropBd.SetValue(WpfBorder.CornerRadiusProperty, new CornerRadius(8));
            dropBd.SetValue(WpfBorder.PaddingProperty, new Thickness(0, 4, 0, 4));
            dropBd.SetBinding(FrameworkElement.MinWidthProperty, new System.Windows.Data.Binding("ActualWidth")
            {
                RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)
            });

            var scroll = new FrameworkElementFactory(typeof(ScrollViewer));
            scroll.SetValue(ScrollViewer.MaxHeightProperty, 240.0);
            var itemsPresenter = new FrameworkElementFactory(typeof(ItemsPresenter));
            scroll.AppendChild(itemsPresenter);
            dropBd.AppendChild(scroll);
            popup.AppendChild(dropBd);
            rootGrid.AppendChild(popup);

            cbTemplate.VisualTree = rootGrid;

            var cbDisabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            cbDisabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45));
            cbTemplate.Triggers.Add(cbDisabled);

            cb.Template = cbTemplate;

            foreach (var item in items) cb.Items.Add(item);
            return cb;
        }

        private const string SliderTemplateXaml = @"
<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                 xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
                 TargetType='Slider'>
    <Grid Height='22'>
        <Border Height='5' CornerRadius='2.5' Background='#27272A' VerticalAlignment='Center' />
        <Track x:Name='PART_Track'>
            <Track.DecreaseRepeatButton>
                <RepeatButton Command='Slider.DecreaseLarge'>
                    <RepeatButton.Template>
                        <ControlTemplate TargetType='RepeatButton'>
                            <Border Height='5' CornerRadius='2.5,0,0,2.5' Background='#8B5CF6' VerticalAlignment='Center' />
                        </ControlTemplate>
                    </RepeatButton.Template>
                </RepeatButton>
            </Track.DecreaseRepeatButton>
            <Track.IncreaseRepeatButton>
                <RepeatButton Command='Slider.IncreaseLarge'>
                    <RepeatButton.Template>
                        <ControlTemplate TargetType='RepeatButton'>
                            <Border Background='Transparent' />
                        </ControlTemplate>
                    </RepeatButton.Template>
                </RepeatButton>
            </Track.IncreaseRepeatButton>
            <Track.Thumb>
                <Thumb Cursor='Hand'>
                    <Thumb.Template>
                        <ControlTemplate TargetType='Thumb'>
                            <Border Width='16' Height='16' CornerRadius='8' Background='#FAFAFA' BorderBrush='#8B5CF6' BorderThickness='2' />
                        </ControlTemplate>
                    </Thumb.Template>
                </Thumb>
            </Track.Thumb>
        </Track>
    </Grid>
    <ControlTemplate.Triggers>
        <Trigger Property='IsEnabled' Value='False'>
            <Setter Property='Opacity' Value='0.4' />
        </Trigger>
    </ControlTemplate.Triggers>
</ControlTemplate>";

        /// <summary>
        /// Creates a sleek shadcn/ui dark Slider with violet active fill and circular thumb.
        /// </summary>
        public static Slider CreateSlider(double min = 0, double max = 100)
        {
            var template = (ControlTemplate)XamlReader.Parse(SliderTemplateXaml);
            return new Slider
            {
                Minimum = min,
                Maximum = max,
                TickFrequency = 5,
                IsSnapToTickEnabled = true,
                Template = template,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        public static void ApplyThemeResources(bool glass)
        {
            var app = Application.Current;
            if (app == null) return;

            if (glass)
            {
                // Clean, vibrant, light-accent frosted glass palette over a 25% black high-blur base
                // Zero dark container fills, zero purple accents (except app logo).
                app.Resources["ThemeAccent"] = Hex("#38BDF8");          // bright sky-cyan highlight
                app.Resources["ThemeAccentDark"] = Hex("#28FFFFFF");    // bright translucent white glass button
                app.Resources["ThemeAccentHover"] = Hex("#45FFFFFF");   // bright hover
                app.Resources["ThemeAccentSoft"] = Hex("#1FFFFFFF");    // clean light glass pill
                app.Resources["ThemeAccentBorder"] = Hex("#52FFFFFF");  // crisp light specular rim
                app.Resources["ThemeElevated"] = Hex("#14FFFFFF");      // NO black fill: light translucent glass
                app.Resources["ThemeMutedBg"] = Hex("#28FFFFFF");       // light hover glass
                app.Resources["ThemeBorder"] = Hex("#2EFFFFFF");        // thin bright hairline
                app.Resources["ThemeBorderHover"] = Hex("#58FFFFFF");
                app.Resources["ThemeTextSecondary"] = Hex("#E4E4E7");
                app.Resources["ThemeTextMuted"] = Hex("#CBD5E1");
                app.Resources["ThemeSuccessSoft"] = Hex("#4522C55E");   // bright emerald glass
                app.Resources["ThemeDestructiveSoft"] = Hex("#36F87171"); // bright coral-red glass

                // Base: pure black at 70% opacity (#B3000000) with high blur + 15% frosted micro-noise
                var outerBg = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0),
                    EndPoint = new Point(1, 1)
                };
                outerBg.GradientStops.Add(new GradientStop(ParseColor("#B3000000"), 0.0)); // 70% black base
                outerBg.GradientStops.Add(new GradientStop(ParseColor("#B8020408"), 0.5)); // 72% black base
                outerBg.GradientStops.Add(new GradientStop(ParseColor("#BD000000"), 1.0)); // 74% black base
                outerBg.Freeze();

                var outerBorder = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0),
                    EndPoint = new Point(1, 1)
                };
                outerBorder.GradientStops.Add(new GradientStop(ParseColor("#85FFFFFF"), 0.0));
                outerBorder.GradientStops.Add(new GradientStop(ParseColor("#26FFFFFF"), 0.5));
                outerBorder.GradientStops.Add(new GradientStop(ParseColor("#55FFFFFF"), 1.0));
                outerBorder.Freeze();

                // Cards: NO black fill — clean light frosted glass (#14FFFFFF -> #0AFFFFFF) with crisp border
                var cardBg = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0),
                    EndPoint = new Point(1, 1)
                };
                cardBg.GradientStops.Add(new GradientStop(ParseColor("#1AFFFFFF"), 0.0));
                cardBg.GradientStops.Add(new GradientStop(ParseColor("#0DFFFFFF"), 1.0));
                cardBg.Freeze();

                app.Resources["SurfaceOuterBg"] = outerBg;
                app.Resources["SurfaceOuterBorder"] = outerBorder;
                app.Resources["SurfaceTitleBar"] = Brushes.Transparent; // seamless 25% black base
                app.Resources["SurfaceSidebar"] = Brushes.Transparent;  // seamless 25% black base
                app.Resources["SurfaceCenterBg"] = Brushes.Transparent;
                app.Resources["SurfaceWell"] = Hex("#12FFFFFF");        // light glass well (no black fill)
                app.Resources["SurfaceCard"] = cardBg;
                app.Resources["SurfaceBorder"] = Hex("#2BFFFFFF");      // crisp thin white glass border
                app.Resources["SurfaceDivider"] = Hex("#20FFFFFF");     // razor-thin elegant panel divider
            }
            else
            {
                // Original Shadcn Zinc Dark + Violet theme
                app.Resources["ThemeAccent"] = Accent;
                app.Resources["ThemeAccentDark"] = AccentDark;
                app.Resources["ThemeAccentHover"] = AccentHover;
                app.Resources["ThemeAccentSoft"] = AccentSoft;
                app.Resources["ThemeAccentBorder"] = AccentBorder;
                app.Resources["ThemeElevated"] = Elevated;
                app.Resources["ThemeMutedBg"] = MutedBg;
                app.Resources["ThemeBorder"] = Border;
                app.Resources["ThemeBorderHover"] = BorderHover;
                app.Resources["ThemeTextSecondary"] = TextSecondary;
                app.Resources["ThemeTextMuted"] = TextMuted;
                app.Resources["ThemeSuccessSoft"] = SuccessSoft;
                app.Resources["ThemeDestructiveSoft"] = DestructiveSoft;

                app.Resources["SurfaceOuterBg"] = Bg;
                app.Resources["SurfaceOuterBorder"] = Border;
                app.Resources["SurfaceTitleBar"] = Sidebar;
                app.Resources["SurfaceSidebar"] = Sidebar;
                app.Resources["SurfaceCenterBg"] = Bg;
                app.Resources["SurfaceWell"] = Bg;
                app.Resources["SurfaceCard"] = Card;
                app.Resources["SurfaceBorder"] = Border;
                app.Resources["SurfaceDivider"] = Border;
            }
        }

        public static void BindCardSurface(WpfBorder border)
        {
            if (border == null) return;
            border.SetResourceReference(WpfBorder.BackgroundProperty, "SurfaceCard");
            border.SetResourceReference(WpfBorder.BorderBrushProperty, "SurfaceBorder");
        }

        public static WpfBorder CreateCard(double padding = 16, double radius = 12)
        {
            var card = new WpfBorder
            {
                Background = Card,
                BorderBrush = Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(radius),
                Padding = new Thickness(padding)
            };
            BindCardSurface(card);
            return card;
        }

        public static WpfBorder CreateBadge(string text, Brush bg, Brush fg, Brush border = null)
        {
            var tb = new TextBlock
            {
                Text = text,
                FontSize = 10.5,
                FontWeight = FontWeights.Medium
            };
            BindBrush(tb, TextBlock.ForegroundProperty, fg);

            var bd = new WpfBorder
            {
                BorderThickness = new Thickness(border != null ? 1 : 0),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 3, 8, 3),
                Child = tb
            };
            BindBrush(bd, WpfBorder.BackgroundProperty, bg);
            BindBrush(bd, WpfBorder.BorderBrushProperty, border ?? Brushes.Transparent);
            return bd;
        }
    }
}
