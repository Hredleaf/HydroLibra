using System;
using System.Collections.Generic;
using System.Text;

namespace HydroLibra.Chemistry
{
    /// <summary>
    ///     按电荷守恒把任意阳离子与阴离子配对为中性物质.
    /// </summary>
    public static class NeutralSubstanceFactory
    {
        /// <summary>
        ///     创建中性物质.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        /// <param name="cationSpeciesId">
        ///     阳离子物种索引.
        /// </param>
        /// <param name="anionSpeciesId">
        ///     阴离子物种索引.
        /// </param>
        /// <returns>
        ///     中性物质实例.
        /// </returns>
        public static NeutralSubstance Create(ChemicalCatalog catalog, int cationSpeciesId, int anionSpeciesId)
        {
            ArgumentNullException.ThrowIfNull(catalog);
            SpeciesInfo cation = catalog.GetSpecies(cationSpeciesId);
            SpeciesInfo anion = catalog.GetSpecies(anionSpeciesId);
            if (cation.Phase != SpeciesPhase.Aqueous || cation.Charge <= 0)
            {
                throw new ArgumentException("所选物种不是水溶液阳离子.", nameof(cationSpeciesId));
            }

            if (anion.Phase != SpeciesPhase.Aqueous || anion.Charge >= 0)
            {
                throw new ArgumentException("所选物种不是水溶液阴离子.", nameof(anionSpeciesId));
            }

            // 按电荷最小公倍数确定阳离子与阴离子配比.
            int chargeCation = cation.Charge;
            int chargeAnion = -anion.Charge;
            int divisor = GreatestCommonDivisor(chargeCation, chargeAnion);
            int cationCount = chargeAnion / divisor;
            int anionCount = chargeCation / divisor;

            // 线性叠加阴阳离子的组分向量与加和摩尔性质.
            int componentCount = catalog.ComponentCount;
            double[] counts = new double[componentCount];
            for (int index = 0; index < componentCount; index++)
            {
                counts[index] =
                    cationCount * cation.ComponentCountsArray[index] +
                    anionCount * anion.ComponentCountsArray[index];
            }

            // 合并元素组成后识别水, 并按规则生成化学式与加和摩尔体积.
            Dictionary<string, int> combinedElements = BuildCombinedElements(cation, cationCount, anion, anionCount);
            bool isWater = catalog.IsWaterElementComposition(combinedElements);
            string key = string.Concat(cation.Key, ":", cationCount.ToString(System.Globalization.CultureInfo.InvariantCulture), "-", anion.Key, ":", anionCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            string formula = isWater ? "H2O" : ResolveFormula(catalog, combinedElements, cationSpeciesId, cation, anion, cationCount, anionCount);
            double molarMass = cationCount * cation.MolarMassGramsPerMole + anionCount * anion.MolarMassGramsPerMole;
            double soluteMolarVolume = cationCount * cation.ApparentMolarVolumeLitersPerMole + anionCount * anion.ApparentMolarVolumeLitersPerMole;

            return new NeutralSubstance(key, formula, cationSpeciesId, anionSpeciesId, cationCount, anionCount, isWater, molarMass, soluteMolarVolume, counts);
        }

        /// <summary>
        ///     按配比合并阳离子与阴离子的元素组成.
        /// </summary>
        /// <param name="cation">
        ///     阳离子物种.
        /// </param>
        /// <param name="cationCount">
        ///     阳离子配比数量.
        /// </param>
        /// <param name="anion">
        ///     阴离子物种.
        /// </param>
        /// <param name="anionCount">
        ///     阴离子配比数量.
        /// </param>
        /// <returns>
        ///     以元素符号为键的合并后原子计数.
        /// </returns>
        private static Dictionary<string, int> BuildCombinedElements(SpeciesInfo cation, int cationCount, SpeciesInfo anion, int anionCount)
        {
            Dictionary<string, int> elements = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, int> pair in cation.Elements)
            {
                elements[pair.Key] = pair.Value * cationCount;
            }

            foreach (KeyValuePair<string, int> pair in anion.Elements)
            {
                if (elements.TryGetValue(pair.Key, out int existing))
                {
                    elements[pair.Key] = existing + pair.Value * anionCount;
                }
                else
                {
                    elements[pair.Key] = pair.Value * anionCount;
                }
            }

            return elements;
        }

        /// <summary>
        ///     解析中性物质的化学式, 优先匹配目录中已有中性物种, 否则按离子类型拼接.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        /// <param name="elements">
        ///     合并后的元素组成.
        /// </param>
        /// <param name="cationSpeciesId">
        ///     阳离子物种索引.
        /// </param>
        /// <param name="cation">
        ///     阳离子物种.
        /// </param>
        /// <param name="anion">
        ///     阴离子物种.
        /// </param>
        /// <param name="cationCount">
        ///     阳离子配比数量.
        /// </param>
        /// <param name="anionCount">
        ///     阴离子配比数量.
        /// </param>
        /// <returns>
        ///     中性物质化学式.
        /// </returns>
        private static string ResolveFormula
        (
            ChemicalCatalog catalog,
            Dictionary<string, int> elements,
            int cationSpeciesId,
            SpeciesInfo cation,
            SpeciesInfo anion,
            int cationCount,
            int anionCount
        )
        {
            // 优先复用目录中元素组成相同的中性物种化学式.
            SpeciesInfo? matched = catalog.FindNeutralSpeciesByElements(elements);
            if (matched != null)
            {
                return matched.Formula;
            }

            // 质子作为阳离子时按酸分子式规则合并氢原子.
            if (catalog.ProtonSpeciesId >= 0 && cationSpeciesId == catalog.ProtonSpeciesId)
            {
                return ResolveAcidFormula(anion, cationCount);
            }

            // 有机阴离子按传统写法把阴离子置于阳离子之前.
            StringBuilder builder = new StringBuilder();
            if (IsOrganicAnion(anion))
            {
                AppendIonPart(builder, anion, anionCount);
                AppendIonPart(builder, cation, cationCount);
                return builder.ToString();
            }

            AppendIonPart(builder, cation, cationCount);
            AppendIonPart(builder, anion, anionCount);
            return builder.ToString();
        }

        /// <summary>
        ///     判断阴离子是否为同时含碳和氢的有机阴离子.
        /// </summary>
        /// <param name="anion">
        ///     阴离子物种.
        /// </param>
        /// <returns>
        ///     化学式以 C 开头且元素组成包含 C 与 H 时返回 true.
        /// </returns>
        private static bool IsOrganicAnion(SpeciesInfo anion)
        {
            return anion.Formula.Length > 0 &&
                anion.Formula[0] == 'C' &&
                anion.Elements.ContainsKey("C") &&
                anion.Elements.ContainsKey("H");
        }

        /// <summary>
        ///     将质子与阴离子化学式合并为酸分子式.
        /// </summary>
        /// <param name="anion">
        ///     阴离子物种.
        /// </param>
        /// <param name="protonCount">
        ///     质子配比数量.
        /// </param>
        /// <returns>
        ///     合并后的酸分子式.
        /// </returns>
        private static string ResolveAcidFormula(SpeciesInfo anion, int protonCount)
        {
            string formula = anion.Formula;
            // 以 H 开头: 把质子数合并进原有的前导氢计数, 如 HSO4 + H -> H2SO4.
            if (formula.Length > 0 && formula[0] == 'H')
            {
                int digitEnd = 1;
                while (digitEnd < formula.Length && char.IsDigit(formula[digitEnd]))
                {
                    digitEnd++;
                }

                int leadingHydrogen = 1;
                if (digitEnd > 1)
                {
                    leadingHydrogen = int.Parse(formula.AsSpan(1, digitEnd - 1), System.Globalization.CultureInfo.InvariantCulture);
                }

                int totalHydrogen = leadingHydrogen + protonCount;
                StringBuilder merged = new StringBuilder();
                merged.Append('H');
                if (totalHydrogen > 1)
                {
                    merged.Append(totalHydrogen.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }

                merged.Append(formula, digitEnd, formula.Length - digitEnd);
                return merged.ToString();
            }

            // 以 O 结尾: 在末尾追加氢原子, 如 OH + H -> H2O.
            if (formula.EndsWith("O", StringComparison.Ordinal))
            {
                StringBuilder appended = new StringBuilder(formula);
                appended.Append('H');
                if (protonCount > 1)
                {
                    appended.Append(protonCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }

                return appended.ToString();
            }

            // 其余情况: 在分子式前端添加氢原子, 如 Cl + H -> HCl.
            StringBuilder prefixed = new StringBuilder();
            prefixed.Append('H');
            if (protonCount > 1)
            {
                prefixed.Append(protonCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            prefixed.Append(formula);
            return prefixed.ToString();
        }

        /// <summary>
        ///     向化学式构造器追加一个带配比计数的离子部分.
        /// </summary>
        /// <param name="builder">
        ///     化学式字符串构造器.
        /// </param>
        /// <param name="species">
        ///     离子物种.
        /// </param>
        /// <param name="count">
        ///     配比数量.
        /// </param>
        private static void AppendIonPart(StringBuilder builder, SpeciesInfo species, int count)
        {
            if (count <= 0)
            {
                return;
            }

            bool isPolyatomic = species.Elements.Count > 1;
            if (count == 1)
            {
                builder.Append(species.Formula);
                return;
            }

            // 多原子离子在计数大于 1 时使用括号, 单原子离子直接追加数字.
            if (isPolyatomic)
            {
                builder.Append('(');
                builder.Append(species.Formula);
                builder.Append(')');
                builder.Append(count.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            else
            {
                builder.Append(species.Formula);
                builder.Append(count.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        /// <summary>
        ///     使用辗转相除法求两个整数的最大公约数.
        /// </summary>
        /// <param name="left">
        ///     第一个整数.
        /// </param>
        /// <param name="right">
        ///     第二个整数.
        /// </param>
        /// <returns>
        ///     两数绝对值的最大公约数.
        /// </returns>
        private static int GreatestCommonDivisor(int left, int right)
        {
            int a = Math.Abs(left);
            int b = Math.Abs(right);
            while (b != 0)
            {
                int remainder = a % b;
                a = b;
                b = remainder;
            }

            return a;
        }
    }
}
