using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using HydroLibra.Chemistry;

namespace HydroLibra.Services
{
    /// <summary>
    ///     化学式 Unicode 上下标与电荷格式化.
    /// </summary>
    public static class ChemicalTextFormatter
    {
        private const string SubscriptDigits = "₀₁₂₃₄₅₆₇₈₉";
        private const string SuperscriptDigits = "⁰¹²³⁴⁵⁶⁷⁸⁹";

        /// <summary>
        ///     将普通公式中的数字转换为 Unicode 下标.
        /// </summary>
        /// <param name="formula">
        ///     普通化学式字符串.
        /// </param>
        /// <returns>
        ///     带下标的化学式.
        /// </returns>
        public static string FormatFormula(string? formula)
        {
            if (string.IsNullOrEmpty(formula))
            {
                return string.Empty;
            }

            StringBuilder builder = new StringBuilder(formula.Length);
            foreach (char character in formula)
            {
                if (character >= '0' && character <= '9')
                {
                    builder.Append(SubscriptDigits[character - '0']);
                }
                else
                {
                    builder.Append(character);
                }
            }

            return builder.ToString();
        }

        /// <summary>
        ///     格式化电荷上标.
        /// </summary>
        /// <param name="charge">
        ///     形式电荷.
        /// </param>
        /// <returns>
        ///     电荷上标字符串.
        /// </returns>
        public static string FormatCharge(int charge)
        {
            if (charge == 0)
            {
                return string.Empty;
            }

            int magnitude = Math.Abs(charge);
            StringBuilder builder = new StringBuilder();
            if (magnitude > 1)
            {
                string digits = magnitude.ToString(CultureInfo.InvariantCulture);
                foreach (char character in digits)
                {
                    builder.Append(SuperscriptDigits[character - '0']);
                }
            }

            builder.Append(charge > 0 ? '⁺' : '⁻');
            return builder.ToString();
        }

        /// <summary>
        ///     格式化物种显示文本: 下标化学式与电荷上标.
        /// </summary>
        /// <param name="species">
        ///     物种信息.
        /// </param>
        /// <returns>
        ///     显示文本.
        /// </returns>
        public static string FormatSpecies(SpeciesInfo species)
        {
            return FormatFormula(species.Formula) + FormatCharge(species.Charge);
        }

        /// <summary>
        ///     将数值转换为 Unicode 上标数字字符串.
        /// </summary>
        /// <param name="digits">
        ///     数字文本.
        /// </param>
        /// <returns>
        ///     上标文本.
        /// </returns>
        public static string ToSuperscript(string digits)
        {
            StringBuilder builder = new StringBuilder(digits.Length);
            foreach (char character in digits)
            {
                if (character >= '0' && character <= '9')
                {
                    builder.Append(SuperscriptDigits[character - '0']);
                }
                else if (character == '-')
                {
                    builder.Append('⁻');
                }
                else if (character == '+')
                {
                    builder.Append('⁺');
                }
                else
                {
                    builder.Append(character);
                }
            }

            return builder.ToString();
        }

        /// <summary>
        ///     检测物种是否为水溶液氢氧根离子.
        /// </summary>
        /// <param name="species">
        ///     物种信息.
        /// </param>
        /// <returns>
        ///     是否为氢氧根.
        /// </returns>
        public static bool IsHydroxide(SpeciesInfo species)
        {
            if (species.Charge != -1)
            {
                return false;
            }

            if (species.Elements.Count != 2)
            {
                return false;
            }

            return species.Elements.TryGetValue("O", out int oxygen) && oxygen == 1 &&
                species.Elements.TryGetValue("H", out int hydrogen) && hydrogen == 1;
        }

        /// <summary>
        ///     根据中性物质离子配对推导酸、碱、盐或水标签.
        /// </summary>
        /// <param name="substance">
        ///     中性物质.
        /// </param>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        /// <returns>
        ///     标签文本.
        /// </returns>
        public static string GetSubstanceKindLabel(NeutralSubstance substance, ChemicalCatalog catalog)
        {
            if (substance.IsWater)
            {
                return "水";
            }

            SpeciesInfo cation = catalog.GetSpecies(substance.CationSpeciesId);
            bool isAcid = cation.Elements.Count == 1 && cation.Elements.TryGetValue("H", out int hydrogen) && hydrogen > 0;
            if (isAcid)
            {
                return "酸";
            }

            SpeciesInfo anion = catalog.GetSpecies(substance.AnionSpeciesId);
            if (IsHydroxide(anion))
            {
                return "碱";
            }

            return "盐";
        }

        /// <summary>
        ///     根据元素组成查找目录中名称匹配的中性物种名称.
        /// </summary>
        /// <param name="substance">
        ///     中性物质.
        /// </param>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        /// <returns>
        ///     名称或组成说明.
        /// </returns>
        public static string GetSubstanceDisplayName(NeutralSubstance substance, ChemicalCatalog catalog)
        {
            string? matched = GetMatchedSubstanceName(substance, catalog);
            if (!string.IsNullOrEmpty(matched))
            {
                return matched;
            }

            SpeciesInfo cation = catalog.GetSpecies(substance.CationSpeciesId);
            SpeciesInfo anion = catalog.GetSpecies(substance.AnionSpeciesId);
            return "由 " + cation.Name + " 与 " + anion.Name + " 组成";
        }

        /// <summary>
        ///     查找目录中元素组成匹配的中性物种名称; 不匹配时返回 null.
        /// </summary>
        /// <param name="substance">
        ///     中性物质.
        /// </param>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        /// <returns>
        ///     匹配名称或 null.
        /// </returns>
        public static string? GetMatchedSubstanceName(NeutralSubstance substance, ChemicalCatalog catalog)
        {
            SpeciesInfo? matched = FindNeutralSpeciesByFormula(substance.Formula, catalog);
            return matched?.Name;
        }

        private static SpeciesInfo? FindNeutralSpeciesByFormula(string formula, ChemicalCatalog catalog)
        {
            for (int index = 0; index < catalog.SpeciesCount; index++)
            {
                SpeciesInfo species = catalog.GetSpecies(index);
                if (species.Charge == 0 && string.Equals(species.Formula, formula, StringComparison.OrdinalIgnoreCase))
                {
                    return species;
                }
            }

            return null;
        }
    }
}
