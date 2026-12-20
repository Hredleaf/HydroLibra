using System;
using System.Collections.Generic;
using System.Text;
using Avalonia.Media;
using HydroLibra.Chemistry;

namespace HydroLibra.Services
{
    /// <summary>
    ///     基于离子属性的稳定配色: 阳离子按电荷取暖色系, 阴离子按电荷取冷色系, 水与中性 / 固相各有独立色域;
    ///     同图表出现颜色冲突时从备用色板补充未使用颜色.
    /// </summary>
    public static class SpeciesColorPalette
    {
        /// <summary>
        ///     备用色板, 用于保证同一图表内曲线颜色互不相同.
        /// </summary>
        public static readonly string[] FallbackHexColors =
        {
            "#FF6B6B",
            "#FF9F43",
            "#FFD166",
            "#8BD450",
            "#3DD68C",
            "#2EC4B6",
            "#42B8F5",
            "#5B8DEF",
            "#8B6BFF",
            "#C86BF5",
            "#FF6FB5",
            "#FF8FA3",
            "#C29B6A",
            "#6FB7C9",
            "#A8C94B",
            "#4FC3A1"
        };

        private static readonly Dictionary<string, string> KnownIonColors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["h"] = "#FF6B6B",
            ["oh"] = "#38BDF8",
            ["mno4"] = "#A855F7",
            ["fe3"] = "#F2A93B",
            ["fe2"] = "#5FD37A",
            ["cu"] = "#3F8CFF",
            ["cunh34"] = "#2F6BFF",
            ["cr2o7"] = "#FF8A47",
            ["mn2"] = "#F5A9C8",
            ["na"] = "#FF9F43",
            ["k"] = "#FFB84D",
            ["nh4"] = "#F7A072",
            ["mg"] = "#FF7B85",
            ["ca"] = "#FF8E6E",
            ["ba"] = "#E85D75",
            ["al"] = "#C56BFF",
            ["zn"] = "#D98CFF",
            ["ag"] = "#B0B8C8",
            ["cl"] = "#3DD68C",
            ["br"] = "#2EC4B6",
            ["i"] = "#8B6BFF",
            ["f"] = "#4FC3A1",
            ["no3"] = "#5BC0EB",
            ["clo"] = "#70D6B2",
            ["clo4"] = "#4DB6AC",
            ["hco3"] = "#5ED1A8",
            ["co3"] = "#42B8F5",
            ["so4"] = "#5B8DEF",
            ["hso4"] = "#6FC3DF",
            ["h2po4"] = "#6BCB9A",
            ["hpo4"] = "#4FB7D9",
            ["po4"] = "#7C83FF",
            ["ch3coo"] = "#4EC9A0",
            ["s"] = "#9B8CFF",
            ["hs"] = "#7FC9B5"
        };

        private static readonly Color[] FallbackColors = BuildColors();
        private static readonly IBrush[] FallbackBrushes = BuildBrushes();
        private static Color[] speciesColors = Array.Empty<Color>();
        private static IBrush[] speciesBrushes = Array.Empty<IBrush>();
        private static string[] speciesHex = Array.Empty<string>();
        private static ChemicalCatalog? initializedCatalog;

        /// <summary>
        ///     备用色数量.
        /// </summary>
        public static int Count => FallbackHexColors.Length;

        /// <summary>
        ///     用化学目录初始化全部物种的属性配色.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        public static void Initialize(ChemicalCatalog catalog)
        {
            ArgumentNullException.ThrowIfNull(catalog);
            if (ReferenceEquals(initializedCatalog, catalog) && speciesColors.Length == catalog.SpeciesCount)
            {
                return;
            }

            initializedCatalog = catalog;
            int count = catalog.SpeciesCount;
            Color[] colors = new Color[count];
            IBrush[] brushes = new IBrush[count];
            string[] hex = new string[count];
            for (int speciesId = 0; speciesId < count; speciesId++)
            {
                Color color = ComputeSpeciesColor(catalog, catalog.GetSpecies(speciesId));
                colors[speciesId] = color;
                brushes[speciesId] = new SolidColorBrush(color);
                hex[speciesId] = FormatHex(color);
            }

            speciesColors = colors;
            speciesBrushes = brushes;
            speciesHex = hex;
        }

        /// <summary>
        ///     获取物种的颜色属性配色索引 (备用色板索引).
        /// </summary>
        /// <param name="speciesId">
        ///     物种索引.
        /// </param>
        /// <returns>
        ///     备用色板索引.
        /// </returns>
        public static int GetColorIndex(int speciesId)
        {
            return (speciesId * 7 + 3) % Count;
        }

        /// <summary>
        ///     获取物种稳定颜色.
        /// </summary>
        /// <param name="speciesId">
        ///     物种索引.
        /// </param>
        /// <returns>
        ///     颜色.
        /// </returns>
        public static Color GetColor(int speciesId)
        {
            if (speciesId >= 0 && speciesId < speciesColors.Length)
            {
                return speciesColors[speciesId];
            }

            if (initializedCatalog != null && speciesId >= 0 && speciesId < initializedCatalog.SpeciesCount)
            {
                return ComputeSpeciesColor(initializedCatalog, initializedCatalog.GetSpecies(speciesId));
            }

            return FromHsl((speciesId * 47) % 360, 0.62, 0.48);
        }

        /// <summary>
        ///     获取物种稳定颜色十六进制字符串.
        /// </summary>
        /// <param name="speciesId">
        ///     物种索引.
        /// </param>
        /// <returns>
        ///     十六进制颜色.
        /// </returns>
        public static string GetHex(int speciesId)
        {
            if (speciesId >= 0 && speciesId < speciesHex.Length)
            {
                return speciesHex[speciesId];
            }

            return FormatHex(GetColor(speciesId));
        }

        /// <summary>
        ///     获取物种稳定画刷.
        /// </summary>
        /// <param name="speciesId">
        ///     物种索引.
        /// </param>
        /// <returns>
        ///     画刷.
        /// </returns>
        public static IBrush GetBrush(int speciesId)
        {
            if (speciesId >= 0 && speciesId < speciesBrushes.Length)
            {
                return speciesBrushes[speciesId];
            }

            return new SolidColorBrush(GetColor(speciesId));
        }

        /// <summary>
        ///     按备用色板索引获取颜色十六进制字符串.
        /// </summary>
        /// <param name="colorIndex">
        ///     备用色板索引.
        /// </param>
        /// <returns>
        ///     十六进制颜色.
        /// </returns>
        public static string HexAt(int colorIndex)
        {
            return FallbackHexColors[NormalizeIndex(colorIndex)];
        }

        /// <summary>
        ///     按备用色板索引获取画刷.
        /// </summary>
        /// <param name="colorIndex">
        ///     备用色板索引.
        /// </param>
        /// <returns>
        ///     画刷.
        /// </returns>
        public static IBrush BrushAt(int colorIndex)
        {
            return FallbackBrushes[NormalizeIndex(colorIndex)];
        }

        private static int NormalizeIndex(int colorIndex)
        {
            int index = colorIndex % Count;
            return index < 0 ? index + Count : index;
        }

        private static Color ComputeSpeciesColor(ChemicalCatalog catalog, SpeciesInfo species)
        {
            if (species.Index == catalog.SolventSpeciesId || species.Phase == SpeciesPhase.Solvent)
            {
                return Color.Parse("#7FD6FF");
            }

            if (species.Index == catalog.ProtonSpeciesId)
            {
                return Color.Parse("#FF6B6B");
            }

            if (species.Index == catalog.HydroxideSpeciesId)
            {
                return Color.Parse("#38BDF8");
            }

            if (KnownIonColors.TryGetValue(species.Id, out string? knownHex))
            {
                return Color.Parse(knownHex);
            }

            uint seed = HashSpecies(species);
            double t = (seed & 0x3FF) / 1023.0;
            double lightT = ((seed >> 10) & 0x3F) / 63.0;
            double hue;
            double saturation;
            double lightness;
            if (species.Charge > 0)
            {
                int charge = species.Charge;
                if (charge == 1)
                {
                    hue = 28 + 28 * t;
                    saturation = 0.78 + 0.06 * lightT;
                    lightness = 0.52 + 0.05 * lightT;
                }
                else if (charge == 2)
                {
                    hue = 4 + 20 * t;
                    saturation = 0.74 + 0.06 * lightT;
                    lightness = 0.52 + 0.05 * lightT;
                }
                else if (charge == 3)
                {
                    hue = 290 + 28 * t;
                    saturation = 0.64 + 0.08 * lightT;
                    lightness = 0.56 + 0.05 * lightT;
                }
                else
                {
                    hue = 270 + 20 * t;
                    saturation = 0.52;
                    lightness = 0.48;
                }
            }
            else if (species.Charge < 0)
            {
                int magnitude = -species.Charge;
                if (magnitude == 1)
                {
                    hue = 142 + 34 * t;
                    saturation = 0.66 + 0.08 * lightT;
                    lightness = 0.42 + 0.06 * lightT;
                }
                else if (magnitude == 2)
                {
                    hue = 192 + 26 * t;
                    saturation = 0.72 + 0.08 * lightT;
                    lightness = 0.48 + 0.05 * lightT;
                }
                else if (magnitude == 3)
                {
                    hue = 234 + 26 * t;
                    saturation = 0.64 + 0.08 * lightT;
                    lightness = 0.54 + 0.05 * lightT;
                }
                else
                {
                    hue = 258 + 18 * t;
                    saturation = 0.5;
                    lightness = 0.48;
                }
            }
            else if (species.Phase == SpeciesPhase.Solid)
            {
                hue = 28 + 26 * t;
                saturation = 0.42 + 0.06 * lightT;
                lightness = 0.44 + 0.05 * lightT;
            }
            else
            {
                hue = 68 + 30 * t;
                saturation = 0.54 + 0.08 * lightT;
                lightness = 0.44 + 0.05 * lightT;
            }

            return FromHsl(hue, saturation, lightness);
        }

        private static uint HashSpecies(SpeciesInfo species)
        {
            string text = species.Formula + "|" + species.Charge.ToString(System.Globalization.CultureInfo.InvariantCulture);
            uint hash = 2166136261;
            for (int index = 0; index < text.Length; index++)
            {
                hash ^= text[index];
                hash *= 16777619;
            }

            List<string> keys = new List<string>(species.Elements.Keys);
            keys.Sort(StringComparer.Ordinal);
            for (int index = 0; index < keys.Count; index++)
            {
                string item = keys[index] + species.Elements[keys[index]].ToString(System.Globalization.CultureInfo.InvariantCulture);
                for (int charIndex = 0; charIndex < item.Length; charIndex++)
                {
                    hash ^= item[charIndex];
                    hash *= 16777619;
                }
            }

            return hash;
        }

        private static Color FromHsl(double hue, double saturation, double lightness)
        {
            double h = hue % 360;
            if (h < 0)
            {
                h += 360;
            }

            double s = Math.Clamp(saturation, 0, 1);
            double l = Math.Clamp(lightness, 0, 1);
            double c = (1 - Math.Abs(2 * l - 1)) * s;
            double x = c * (1 - Math.Abs(h / 60.0 % 2 - 1));
            double m = l - c / 2;
            double r;
            double g;
            double b;
            if (h < 60)
            {
                r = c;
                g = x;
                b = 0;
            }
            else if (h < 120)
            {
                r = x;
                g = c;
                b = 0;
            }
            else if (h < 180)
            {
                r = 0;
                g = c;
                b = x;
            }
            else if (h < 240)
            {
                r = 0;
                g = x;
                b = c;
            }
            else if (h < 300)
            {
                r = x;
                g = 0;
                b = c;
            }
            else
            {
                r = c;
                g = 0;
                b = x;
            }

            return Color.FromRgb
            (
                (byte)Math.Round(Math.Clamp(r + m, 0, 1) * 255),
                (byte)Math.Round(Math.Clamp(g + m, 0, 1) * 255),
                (byte)Math.Round(Math.Clamp(b + m, 0, 1) * 255)
            );
        }

        private static string FormatHex(Color color)
        {
            return "#" + color.R.ToString("X2") + color.G.ToString("X2") + color.B.ToString("X2");
        }

        private static Color[] BuildColors()
        {
            Color[] colors = new Color[FallbackHexColors.Length];
            for (int index = 0; index < FallbackHexColors.Length; index++)
            {
                colors[index] = Color.Parse(FallbackHexColors[index]);
            }

            return colors;
        }

        private static IBrush[] BuildBrushes()
        {
            IBrush[] brushes = new IBrush[FallbackColors.Length];
            for (int index = 0; index < FallbackColors.Length; index++)
            {
                brushes[index] = new SolidColorBrush(FallbackColors[index]);
            }

            return brushes;
        }
    }
}
