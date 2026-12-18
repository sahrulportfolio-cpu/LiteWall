using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace LiteWall
{
    /// <summary>
    /// Crisp vector Lucide icons (24x24 viewBox, rounded 1.85px stroke) with zero external dependencies.
    /// </summary>
    public static class LucideIcons
    {
        private static readonly Dictionary<string, string[]> Paths = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "layout-grid", new[]
            {
                "M3,5 A2,2 0 0 1 5,3 H8 A2,2 0 0 1 10,5 V8 A2,2 0 0 1 8,10 H5 A2,2 0 0 1 3,8 Z",
                "M14,5 A2,2 0 0 1 16,3 H19 A2,2 0 0 1 21,5 V8 A2,2 0 0 1 19,10 H16 A2,2 0 0 1 14,8 Z",
                "M14,16 A2,2 0 0 1 16,14 H19 A2,2 0 0 1 21,16 V19 A2,2 0 0 1 19,21 H16 A2,2 0 0 1 14,19 Z",
                "M3,16 A2,2 0 0 1 5,14 H8 A2,2 0 0 1 10,16 V19 A2,2 0 0 1 8,21 H5 A2,2 0 0 1 3,19 Z"
            }},
            { "star", new[]
            {
                "M12,2 L15.09,8.26 L22,9.27 L17,14.14 L18.18,21.02 L12,17.77 L5.82,21.02 L7,14.14 L2,9.27 L8.91,8.26 Z"
            }},
            { "compass", new[]
            {
                "M12,2 A10,10 0 1 0 12,22 A10,10 0 1 0 12,2 Z",
                "M16.24,7.76 L14.12,14.12 L7.76,16.24 L9.88,9.88 Z"
            }},
            { "globe", new[]
            {
                "M12,2 A10,10 0 1 0 12,22 A10,10 0 1 0 12,2 Z",
                "M2,12 H22",
                "M12,2 A15.3,15.3 0 0 1 16,12 A15.3,15.3 0 0 1 12,22 A15.3,15.3 0 0 1 8,12 A15.3,15.3 0 0 1 12,2 Z"
            }},
            { "monitor", new[]
            {
                "M4,3 H20 A2,2 0 0 1 22,5 V15 A2,2 0 0 1 20,17 H4 A2,2 0 0 1 2,15 V5 A2,2 0 0 1 4,3 Z",
                "M8,21 H16",
                "M12,17 V21"
            }},
            { "settings", new[]
            {
                "M12,9 A3,3 0 1 0 12,15 A3,3 0 1 0 12,9 Z",
                "M19.4,15 A1.65,1.65 0 0 0 19.73,16.82 L19.79,16.88 A2,2 0 1 1 16.96,19.71 L16.9,19.65 A1.65,1.65 0 0 0 15.08,19.32 A1.65,1.65 0 0 0 14.08,20.83 V21 A2,2 0 1 1 10.08,21 V20.91 A1.65,1.65 0 0 0 9,19.4 A1.65,1.65 0 0 0 7.18,19.73 L7.12,19.79 A2,2 0 1 1 4.29,16.96 L4.35,16.9 A1.65,1.65 0 0 0 4.68,15.08 A1.65,1.65 0 0 0 3.17,14.08 H3 A2,2 0 1 1 3,10.08 H3.09 A1.65,1.65 0 0 0 4.6,9 A1.65,1.65 0 0 0 4.27,7.18 L4.21,7.12 A2,2 0 1 1 7.04,4.29 L7.1,4.35 A1.65,1.65 0 0 0 8.92,4.68 H9 A1.65,1.65 0 0 0 10,3.17 V3 A2,2 0 1 1 14,3 V3.09 A1.65,1.65 0 0 0 15,4.6 A1.65,1.65 0 0 0 16.82,4.27 L16.88,4.21 A2,2 0 1 1 19.71,7.04 L19.65,7.1 A1.65,1.65 0 0 0 19.32,8.92 V9 A1.65,1.65 0 0 0 20.83,10 H21 A2,2 0 1 1 21,14 H20.91 A1.65,1.65 0 0 0 19.4,15 Z"
            }},
            { "plus", new[] { "M12,5 V19", "M5,12 H19" }},
            { "search", new[]
            {
                "M11,3 A8,8 0 1 0 11,19 A8,8 0 1 0 11,3 Z",
                "M21,21 L16.65,16.65"
            }},
            { "play", new[] { "M6,4 L20,12 L6,20 Z" }},
            { "pause", new[]
            {
                "M6,4 H10 V20 H6 Z",
                "M14,4 H18 V20 H14 Z"
            }},
            { "trash-2", new[]
            {
                "M3,6 H21",
                "M19,6 V20 A2,2 0 0 1 17,22 H7 A2,2 0 0 1 5,20 V6",
                "M8,6 V4 A2,2 0 0 1 10,2 H14 A2,2 0 0 1 16,4 V6",
                "M10,11 V17",
                "M14,11 V17"
            }},
            { "zap", new[] { "M13,2 L3,14 H12 L11,22 L21,10 H12 Z" }},
            { "folder-open", new[]
            {
                "M6,14 L7.5,8.5 A2,2 0 0 1 9.4,7 H20 A2,2 0 0 1 21.9,9.5 L20.4,17.5 A2,2 0 0 1 18.5,19 H4 A2,2 0 0 1 2,17 V5 A2,2 0 0 1 4,3 H8.5 A2,2 0 0 1 10.2,4 L11,5.5 A2,2 0 0 0 12.7,6.5 H19"
            }},
            { "external-link", new[]
            {
                "M15,3 H21 V9",
                "M10,14 L21,3",
                "M18,13 V19 A2,2 0 0 1 16,21 H5 A2,2 0 0 1 3,19 V8 A2,2 0 0 1 5,6 H11"
            }},
            { "chevron-down", new[] { "M6,9 L12,15 L18,9" }},
            { "chevron-up", new[] { "M18,15 L12,9 L6,15" }},
            { "volume-2", new[]
            {
                "M11,5 L6,9 H2 V15 H6 L11,19 Z",
                "M15.54,8.46 A5,5 0 0 1 15.54,15.54",
                "M19.07,4.93 A10,10 0 0 1 19.07,19.07"
            }},
            { "volume-x", new[]
            {
                "M11,5 L6,9 H2 V15 H6 L11,19 Z",
                "M22,9 L16,15",
                "M16,9 L22,15"
            }},
            { "minimize-2", new[]
            {
                "M4,14 H10 V20",
                "M20,10 H14 V4",
                "M14,10 L21,3",
                "M3,21 L10,14"
            }},
            { "power", new[]
            {
                "M12,2 V12",
                "M18.36,6.64 A9,9 0 1 1 5.64,6.64"
            }},
            { "check", new[] { "M20,6 L9,17 L4,12" }},
            { "film", new[]
            {
                "M4,3 H20 A2,2 0 0 1 22,5 V19 A2,2 0 0 1 20,21 H4 A2,2 0 0 1 2,19 V5 A2,2 0 0 1 4,3 Z",
                "M7,3 V21",
                "M17,3 V21",
                "M2,12 H22",
                "M2,7.5 H7",
                "M2,16.5 H7",
                "M17,7.5 H22",
                "M17,16.5 H22"
            }},
            { "hard-drive", new[]
            {
                "M22,12 H2",
                "M5.45,5.11 L2,12 V18 A2,2 0 0 0 4,20 H20 A2,2 0 0 0 22,18 V12 L18.55,5.11 A2,2 0 0 0 16.76,4 H7.24 A2,2 0 0 0 5.45,5.11 Z",
                "M6,16 H6.01",
                "M10,16 H10.01"
            }},
            { "calendar", new[]
            {
                "M4,4 H20 A2,2 0 0 1 22,6 V20 A2,2 0 0 1 20,22 H4 A2,2 0 0 1 2,20 V6 A2,2 0 0 1 4,4 Z",
                "M16,2 V6",
                "M8,2 V6",
                "M2,10 H22"
            }},
            { "sliders", new[]
            {
                "M4,21 V14", "M4,10 V3",
                "M12,21 V12", "M12,8 V3",
                "M20,21 V16", "M20,12 V3",
                "M1,14 H7", "M9,8 H15", "M17,16 H23"
            }},
            { "minus", new[] { "M5,12 H19" }},
            { "square", new[] { "M5,5 H19 V19 H5 Z" }},
            { "x", new[] { "M18,6 L6,18", "M6,6 L18,18" }},
            { "image", new[]
            {
                "M5,3 H19 A2,2 0 0 1 21,5 V19 A2,2 0 0 1 19,21 H5 A2,2 0 0 1 3,19 V5 A2,2 0 0 1 5,3 Z",
                "M9,8.5 A1.5,1.5 0 1 0 9,11.5 A1.5,1.5 0 1 0 9,8.5 Z",
                "M21,15 L16,10 L5,21"
            }},
            { "sparkles", new[]
            {
                "M12,3 L14.5,9.5 L21,12 L14.5,14.5 L12,21 L9.5,14.5 L3,12 L9.5,9.5 Z"
            }},
            { "bug", new[]
            {
                "M8,9 A4,4 0 0 1 16,9 V15 A4,4 0 0 1 8,15 Z",
                "M9,5 L7,3",
                "M15,5 L17,3",
                "M4,12 H8",
                "M16,12 H20",
                "M5,8 L8,10",
                "M19,8 L16,10",
                "M5,17 L8,15",
                "M19,17 L16,15"
            }},
            { "activity", new[]
            {
                "M22,12 H18 L15,21 L9,3 L6,12 H2"
            }},
            { "cpu", new[]
            {
                "M6,4 H18 A2,2 0 0 1 20,6 V18 A2,2 0 0 1 18,20 H6 A2,2 0 0 1 4,18 V6 A2,2 0 0 1 6,4 Z",
                "M9,9 H15 V15 H9 Z",
                "M9,1 V4", "M15,1 V4",
                "M9,20 V23", "M15,20 V23",
                "M20,9 H23", "M20,14 H23",
                "M1,9 H4", "M1,14 H4"
            }}
        };

        public static UIElement Create(string name, double size, Brush stroke, bool filled = false, double strokeThickness = 1.85)
        {
            var canvas = new Canvas { Width = 24, Height = 24 };
            string[] dataList;
            if (Paths.TryGetValue(name, out dataList))
            {
                foreach (var d in dataList)
                {
                    var path = new Path
                    {
                        Data = Geometry.Parse(d),
                        Stroke = stroke,
                        StrokeThickness = strokeThickness,
                        StrokeStartLineCap = PenLineCap.Round,
                        StrokeEndLineCap = PenLineCap.Round,
                        StrokeLineJoin = PenLineJoin.Round,
                        Fill = filled ? stroke : Brushes.Transparent
                    };
                    canvas.Children.Add(path);
                }
            }

            return new Viewbox
            {
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                Child = canvas,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
        }
    }
}
