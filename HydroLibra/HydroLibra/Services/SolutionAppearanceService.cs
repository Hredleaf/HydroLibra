using System;
using System.Collections.Generic;
using Avalonia.Media;
using HydroLibra.Chemistry;
using HydroLibra.Equilibrium;
using HydroLibra.Models;

namespace HydroLibra.Services
{
    /// <summary>
    ///     根据溶液平衡快照推导溶液颜色与沉淀颜色层.
    /// </summary>
    public static class SolutionAppearanceService
    {
        private static readonly Color ClearWaterColor = Color.Parse("#DDF3FF");

        private static readonly Dictionary<string, Color> ColoredDyes = new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase)
        {
            ["mno4"] = Color.Parse("#A855F7"),
            ["fe3"] = Color.Parse("#F2A93B"),
            ["fe2"] = Color.Parse("#67D67C"),
            ["cu"] = Color.Parse("#3F8CFF"),
            ["cunh34"] = Color.Parse("#2F6BFF"),
            ["cr2o7"] = Color.Parse("#FF8A47"),
            ["mn2"] = Color.Parse("#F5A9C8"),
            ["fes"] = Color.Parse("#4A4A55")
        };

        private static readonly Dictionary<string, Color> SolidColors = new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase)
        {
            ["aloh3s"] = Color.Parse("#F3F0E6"),
            ["feoh3s"] = Color.Parse("#C26A3D"),
            ["feoh2s"] = Color.Parse("#8DC48B"),
            ["cuoh2s"] = Color.Parse("#4CA6F5"),
            ["znoh2s"] = Color.Parse("#EEF5FA"),
            ["mgoh2s"] = Color.Parse("#F2F8FC"),
            ["caoh2s"] = Color.Parse("#F7FAFD"),
            ["mnoh2s"] = Color.Parse("#E9BCD0"),
            ["caco3s"] = Color.Parse("#F5F1E8"),
            ["baco3s"] = Color.Parse("#F8F4EA"),
            ["mgco3s"] = Color.Parse("#F1F7FB"),
            ["ag2co3s"] = Color.Parse("#F3DE9B"),
            ["caso4s"] = Color.Parse("#F2F8FC"),
            ["baso4s"] = Color.Parse("#FAFCFE"),
            ["ag2so4s"] = Color.Parse("#F6F0E2"),
            ["agcl"] = Color.Parse("#FBFBF7"),
            ["agbr"] = Color.Parse("#F2E2A2"),
            ["agi"] = Color.Parse("#F6DE8A"),
            ["caso3s"] = Color.Parse("#F4F9FC"),
            ["baso3s"] = Color.Parse("#F8FAFC"),
            ["cus"] = Color.Parse("#3E3E4F"),
            ["zns"] = Color.Parse("#F4F5E8"),
            ["fes"] = Color.Parse("#464B5A"),
            ["ag2s"] = Color.Parse("#343444"),
            ["mns"] = Color.Parse("#E7C1D0"),
            ["ag3po4"] = Color.Parse("#F5D56A"),
            ["ca3po42"] = Color.Parse("#F4F1E7")
        };

        /// <summary>
        ///     计算溶液颜色: 以清水色为底, 按有色粒子浓度叠加显色.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        /// <param name="snapshot">
        ///     平衡快照.
        /// </param>
        /// <returns>
        ///     溶液颜色.
        /// </returns>
        public static Color ComputeSolutionColor(ChemicalCatalog catalog, EquilibriumSnapshot snapshot)
        {
            double totalWeight = 0;
            double red = 0;
            double green = 0;
            double blue = 0;
            for (int speciesId = 0; speciesId < catalog.SpeciesCount; speciesId++)
            {
                SpeciesInfo info = catalog.GetSpecies(speciesId);
                if (info.Phase != SpeciesPhase.Aqueous && info.Phase != SpeciesPhase.Solvent)
                {
                    continue;
                }

                if (!ColoredDyes.TryGetValue(info.Id, out Color dye))
                {
                    continue;
                }

                double concentration = snapshot.GetConcentration(speciesId);
                if (!(concentration > 1e-12))
                {
                    continue;
                }

                double weight = Math.Min(6.0, concentration * 600.0);
                totalWeight += weight;
                red += dye.R * weight;
                green += dye.G * weight;
                blue += dye.B * weight;
            }

            if (totalWeight <= 1e-9)
            {
                return ClearWaterColor;
            }

            Color tint = Color.FromRgb
            (
                (byte)Math.Round(red / totalWeight),
                (byte)Math.Round(green / totalWeight),
                (byte)Math.Round(blue / totalWeight)
            );
            double alpha = Math.Clamp(1 - Math.Exp(-totalWeight * 0.55), 0, 0.88);
            return Lerp(ClearWaterColor, tint, alpha);
        }

        /// <summary>
        ///     计算沉淀颜色层.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        /// <param name="snapshot">
        ///     平衡快照.
        /// </param>
        /// <returns>
        ///     沉淀层列表.
        /// </returns>
        public static IReadOnlyList<PrecipitateLayer> ComputePrecipitateLayers(ChemicalCatalog catalog, EquilibriumSnapshot snapshot)
        {
            List<PrecipitateLayer>? layers = null;
            for (int speciesId = 0; speciesId < catalog.SpeciesCount; speciesId++)
            {
                SpeciesInfo info = catalog.GetSpecies(speciesId);
                if (info.Phase != SpeciesPhase.Solid)
                {
                    continue;
                }

                double amount = snapshot.GetAmount(speciesId);
                if (!(amount > 1e-12))
                {
                    continue;
                }

                Color color = SolidColors.TryGetValue(info.Id, out Color known)
                    ? known
                    : SpeciesColorPalette.GetColor(speciesId);
                double weight = amount * Math.Max(1.0, info.MolarMassGramsPerMole);
                layers ??= new List<PrecipitateLayer>();
                layers.Add(new PrecipitateLayer(color, weight));
            }

            if (layers == null)
            {
                return Array.Empty<PrecipitateLayer>();
            }

            return layers;
        }

        private static Color Lerp(Color from, Color to, double amount)
        {
            double t = Math.Clamp(amount, 0, 1);
            return Color.FromRgb
            (
                (byte)Math.Round(from.R + (to.R - from.R) * t),
                (byte)Math.Round(from.G + (to.G - from.G) * t),
                (byte)Math.Round(from.B + (to.B - from.B) * t)
            );
        }
    }
}
