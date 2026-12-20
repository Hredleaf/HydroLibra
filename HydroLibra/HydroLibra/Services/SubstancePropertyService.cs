using System;
using System.Collections.Generic;
using System.Globalization;
using HydroLibra.Chemistry;
using HydroLibra.Models;

namespace HydroLibra.Services
{
    /// <summary>
    ///     从化学目录反应通用推导中性物质的 Ka / pKa / Kb / pKb / Kw 常数.
    /// </summary>
    public sealed class SubstancePropertyService
    {
        // 常数不可用时的占位文本.
        private const string MissingValue = "-";
        /// <summary>
        ///     化学目录.
        /// </summary>
        private readonly ChemicalCatalog catalog;
        /// <summary>
        ///     目录中识别出的全部酸解离反应.
        /// </summary>
        private readonly List<AcidReaction> acidReactions = new List<AcidReaction>();
        /// <summary>
        ///     酸物种索引到对应酸解离反应的映射.
        /// </summary>
        private readonly Dictionary<int, AcidReaction> acidBySpecies = new Dictionary<int, AcidReaction>();
        /// <summary>
        ///     共轭碱物种索引到对应酸解离反应的映射.
        /// </summary>
        private readonly Dictionary<int, AcidReaction> acidByConjugate = new Dictionary<int, AcidReaction>();
        /// <summary>
        ///     水的自电离 logKw, 目录中不存在时保持 null.
        /// </summary>
        private readonly double? logKw;

        /// <summary>
        ///     构造物质常数推导服务.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        public SubstancePropertyService(ChemicalCatalog catalog)
        {
            ArgumentNullException.ThrowIfNull(catalog);
            this.catalog = catalog;
            // 扫描目录反应: 识别水自电离与单质子酸解离, 其余反应忽略.
            foreach (ReactionInfo reaction in catalog.Reactions)
            {
                if (reaction.IsSolidDissolution)
                {
                    continue;
                }

                // 水自电离反应只记录首次得到的 logKw.
                if (TryReadWaterAutoionization(reaction, out double kwLog))
                {
                    logKw ??= kwLog;
                    continue;
                }

                // 酸解离反应同时登记酸物种与共轭碱物种两个方向.
                if (TryReadAcidDissociation(reaction, out AcidReaction? acid))
                {
                    acidReactions.Add(acid!);
                    acidBySpecies[acid!.AcidSpeciesId] = acid;
                    if (acid.ConjugateSpeciesId >= 0 && !acidByConjugate.ContainsKey(acid.ConjugateSpeciesId))
                    {
                        acidByConjugate[acid.ConjugateSpeciesId] = acid;
                    }
                }
            }
        }

        /// <summary>
        ///     推导指定中性物质的相关常数列表.
        /// </summary>
        /// <param name="substance">
        ///     中性物质.
        /// </param>
        /// <returns>
        ///     按 Ka / pKa / Kb / pKb / Kw 顺序排列的常数列表.
        /// </returns>
        public IReadOnlyList<SubstanceConstantInfo> GetConstants(NeutralSubstance? substance)
        {
            List<SubstanceConstantInfo> result = new List<SubstanceConstantInfo>();
            if (substance == null)
            {
                return result;
            }

            // 按常数类型与物种索引去重, 避免同一条目重复出现.
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            double pKw = logKw.HasValue ? -logKw.Value : double.NaN;

            // 水只给出 Kw 与 pKw; 酸、碱、盐分别推导对应的共轭常数.
            if (substance.IsWater)
            {
                AddWaterConstants(result, seen, pKw);
                return result;
            }

            string kindLabel = ChemicalTextFormatter.GetSubstanceKindLabel(substance, catalog);
            if (kindLabel == "酸")
            {
                AddAcidConstants(result, seen, substance);
            }
            else if (kindLabel == "碱")
            {
                AddBaseConstants(result, seen, substance, pKw);
            }
            else
            {
                AddSaltConstants(result, seen, substance, pKw);
            }

            return result;
        }

        /// <summary>
        ///     为酸类物质推导相关的 Ka 与 pKa 常数条目.
        /// </summary>
        /// <param name="result">
        ///     输出常数列表.
        /// </param>
        /// <param name="seen">
        ///     已输出条目的去重集合.
        /// </param>
        /// <param name="substance">
        ///     中性物质.
        /// </param>
        private void AddAcidConstants(List<SubstanceConstantInfo> result, HashSet<string> seen, NeutralSubstance substance)
        {
            // 收集物质实际占用的组分, 仅匹配使用这些组分的酸解离反应.
            HashSet<int> activeComponents = new HashSet<int>();
            ReadOnlySpan<double> counts = substance.ComponentCounts.Span;
            for (int component = 0; component < counts.Length; component++)
            {
                if (counts[component] > 0)
                {
                    activeComponents.Add(component);
                }
            }

            List<AcidReaction> matched = new List<AcidReaction>();
            foreach (AcidReaction acid in acidReactions)
            {
                if (ReactionUsesOnlyComponents(acid.Reaction, activeComponents))
                {
                    matched.Add(acid);
                }
            }

            // 若目录中没有与物质化学式一致的酸物种, 追加仅含化学式的占位常数.
            bool parentCovered = false;
            foreach (AcidReaction acid in matched)
            {
                SpeciesInfo acidSpecies = catalog.GetSpecies(acid.AcidSpeciesId);
                if (string.Equals(acidSpecies.Formula, substance.Formula, StringComparison.OrdinalIgnoreCase))
                {
                    parentCovered = true;
                    break;
                }
            }

            if (!parentCovered)
            {
                AddAcidPair(result, seen, -1, ChemicalTextFormatter.FormatFormula(substance.Formula), null);
            }

            // 为每个匹配的酸物种添加 Ka 与 pKa 条目.
            foreach (AcidReaction acid in matched)
            {
                SpeciesInfo species = catalog.GetSpecies(acid.AcidSpeciesId);
                AddAcidPair(result, seen, acid.AcidSpeciesId, ChemicalTextFormatter.FormatSpecies(species), acid.PKa);
            }
        }

        /// <summary>
        ///     为碱类物质推导相关的 Kb 与 pKb 常数条目.
        /// </summary>
        /// <param name="result">
        ///     输出常数列表.
        /// </param>
        /// <param name="seen">
        ///     已输出条目的去重集合.
        /// </param>
        /// <param name="substance">
        ///     中性物质.
        /// </param>
        /// <param name="pKw">
        ///     水的 pKw, 不可用时为 NaN.
        /// </param>
        private void AddBaseConstants(List<SubstanceConstantInfo> result, HashSet<string> seen, NeutralSubstance substance, double pKw)
        {
            // 阳离子本身是酸物种时, 其共轭碱的 pKb = pKw - pKa.
            if (acidBySpecies.TryGetValue(substance.CationSpeciesId, out AcidReaction? cationAcid) && cationAcid.ConjugateSpeciesId >= 0)
            {
                SpeciesInfo baseSpecies = catalog.GetSpecies(cationAcid.ConjugateSpeciesId);
                AddBasePair(result, seen, cationAcid.ConjugateSpeciesId, ChemicalTextFormatter.FormatSpecies(baseSpecies), cationAcid.PKa, pKw);
                return;
            }

            // 无法定位共轭碱时, 以物质化学式生成不可计算的占位条目.
            AddBasePair(result, seen, -1, ChemicalTextFormatter.FormatFormula(substance.Formula), null, pKw);
        }

        /// <summary>
        ///     为盐类物质推导共轭酸的 Ka / pKa 与共轭碱的 Kb / pKb 常数条目.
        /// </summary>
        /// <param name="result">
        ///     输出常数列表.
        /// </param>
        /// <param name="seen">
        ///     已输出条目的去重集合.
        /// </param>
        /// <param name="substance">
        ///     中性物质.
        /// </param>
        /// <param name="pKw">
        ///     水的 pKw, 不可用时为 NaN.
        /// </param>
        private void AddSaltConstants(List<SubstanceConstantInfo> result, HashSet<string> seen, NeutralSubstance substance, double pKw)
        {
            // 阴离子对应共轭酸的 Ka/pKa, 阳离子对应共轭碱的 Kb/pKb.
            int anionId = substance.AnionSpeciesId;
            int cationId = substance.CationSpeciesId;
            if (acidByConjugate.TryGetValue(anionId, out AcidReaction? anionAcid))
            {
                SpeciesInfo acidSpecies = catalog.GetSpecies(anionAcid.AcidSpeciesId);
                AddAcidPair(result, seen, anionAcid.AcidSpeciesId, ChemicalTextFormatter.FormatSpecies(acidSpecies), anionAcid.PKa);
            }
            else
            {
                // 无匹配反应时仅由离子合成共轭酸化学式, 常数显示为缺失.
                string acidFormula = ResolveConjugateAcidFormula(anionId);
                AddAcidPair(result, seen, -1, ChemicalTextFormatter.FormatFormula(acidFormula), null);
            }

            // 阳离子本身是酸物种时可由其共轭碱推导 Kb 与 pKb.
            if (acidBySpecies.TryGetValue(cationId, out AcidReaction? cationAcid) && cationAcid.ConjugateSpeciesId >= 0)
            {
                SpeciesInfo baseSpecies = catalog.GetSpecies(cationAcid.ConjugateSpeciesId);
                AddBasePair(result, seen, cationAcid.ConjugateSpeciesId, ChemicalTextFormatter.FormatSpecies(baseSpecies), cationAcid.PKa, pKw);
            }
            else
            {
                string baseFormula = ResolveConjugateBaseFormula(cationId);
                AddBasePair(result, seen, -1, ChemicalTextFormatter.FormatFormula(baseFormula), null, pKw);
            }
        }

        /// <summary>
        ///     依据质子与阴离子合成共轭酸的化学式.
        /// </summary>
        /// <param name="anionId">
        ///     阴离子物种索引.
        /// </param>
        /// <returns>
        ///     共轭酸化学式.
        /// </returns>
        private string ResolveConjugateAcidFormula(int anionId)
        {
            if (catalog.ProtonSpeciesId >= 0)
            {
                NeutralSubstance acid = NeutralSubstanceFactory.Create(catalog, catalog.ProtonSpeciesId, anionId);
                return acid.Formula;
            }

            return catalog.GetSpecies(anionId).Formula;
        }

        /// <summary>
        ///     依据阳离子与氢氧根合成共轭碱的化学式.
        /// </summary>
        /// <param name="cationId">
        ///     阳离子物种索引.
        /// </param>
        /// <returns>
        ///     共轭碱化学式.
        /// </returns>
        private string ResolveConjugateBaseFormula(int cationId)
        {
            if (catalog.HydroxideSpeciesId >= 0)
            {
                NeutralSubstance baseSubstance = NeutralSubstanceFactory.Create(catalog, cationId, catalog.HydroxideSpeciesId);
                return baseSubstance.Formula;
            }

            return catalog.GetSpecies(cationId).Formula;
        }

        /// <summary>
        ///     判断反应是否为水自电离并提取其 logKw.
        /// </summary>
        /// <param name="reaction">
        ///     待检查的反应.
        /// </param>
        /// <param name="kwLog">
        ///     输出水的自电离 logKw.
        /// </param>
        /// <returns>
        ///     反应为水自电离时返回 true.
        /// </returns>
        private bool TryReadWaterAutoionization(ReactionInfo reaction, out double kwLog)
        {
            kwLog = 0;
            if (catalog.ProtonSpeciesId < 0 || catalog.HydroxideSpeciesId < 0)
            {
                return false;
            }

            // 仅接受单个溶剂反应物且产物同时包含质子与氢氧根的非固相反应.
            if (reaction.Reactants.Count != 1 || reaction.Reactants[0].SpeciesId != catalog.SolventSpeciesId)
            {
                return false;
            }

            bool hasProton = false;
            bool hasHydroxide = false;
            foreach (ReactionTerm term in reaction.Products)
            {
                SpeciesInfo species = catalog.GetSpecies(term.SpeciesId);
                if (species.Phase == SpeciesPhase.Solid)
                {
                    return false;
                }

                if (term.SpeciesId == catalog.ProtonSpeciesId)
                {
                    hasProton = true;
                }
                else if (term.SpeciesId == catalog.HydroxideSpeciesId)
                {
                    hasHydroxide = true;
                }
            }

            if (!hasProton || !hasHydroxide)
            {
                return false;
            }

            kwLog = reaction.LogK;
            return true;
        }

        /// <summary>
        ///     判断反应是否为单质子酸解离, 并提取酸物种、共轭碱与 pKa.
        /// </summary>
        /// <param name="reaction">
        ///     待检查的反应.
        /// </param>
        /// <param name="result">
        ///     输出识别出的酸解离反应记录.
        /// </param>
        /// <returns>
        ///     反应为单质子酸解离时返回 true.
        /// </returns>
        private bool TryReadAcidDissociation(ReactionInfo reaction, out AcidReaction? result)
        {
            result = null;
            if (catalog.ProtonSpeciesId < 0)
            {
                return false;
            }

            // 要求单一水溶液酸反应物, 产物包含质子与唯一共轭碱, 且 pKa = -logK.
            if (reaction.Reactants.Count != 1 || reaction.Products.Count < 2)
            {
                return false;
            }

            int acidId = reaction.Reactants[0].SpeciesId;
            SpeciesInfo acidSpecies = catalog.GetSpecies(acidId);
            if (acidSpecies.Phase != SpeciesPhase.Aqueous || acidId == catalog.SolventSpeciesId)
            {
                return false;
            }

            bool hasProton = false;
            int conjugateId = -1;
            foreach (ReactionTerm term in reaction.Products)
            {
                SpeciesInfo product = catalog.GetSpecies(term.SpeciesId);
                if (product.Phase == SpeciesPhase.Solid)
                {
                    return false;
                }

                if (term.SpeciesId == catalog.ProtonSpeciesId)
                {
                    hasProton = true;
                }
                else if (product.Phase == SpeciesPhase.Aqueous && term.SpeciesId != catalog.SolventSpeciesId && conjugateId < 0)
                {
                    conjugateId = term.SpeciesId;
                }
            }

            if (!hasProton || conjugateId < 0)
            {
                return false;
            }

            result = new AcidReaction(reaction, acidId, conjugateId, -reaction.LogK);
            return true;
        }

        /// <summary>
        ///     判断反应涉及的全部物种是否只使用给定组分.
        /// </summary>
        /// <param name="reaction">
        ///     待检查的反应.
        /// </param>
        /// <param name="activeComponents">
        ///     允许使用的组分索引集合.
        /// </param>
        /// <returns>
        ///     反应物与产物物种均只使用给定组分时返回 true.
        /// </returns>
        private bool ReactionUsesOnlyComponents(ReactionInfo reaction, HashSet<int> activeComponents)
        {
            foreach (ReactionTerm term in reaction.Reactants)
            {
                if (!SpeciesUsesOnlyComponents(term.SpeciesId, activeComponents))
                {
                    return false;
                }
            }

            foreach (ReactionTerm term in reaction.Products)
            {
                if (!SpeciesUsesOnlyComponents(term.SpeciesId, activeComponents))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        ///     判断物种是否只使用给定组分.
        /// </summary>
        /// <param name="speciesId">
        ///     物种索引.
        /// </param>
        /// <param name="activeComponents">
        ///     允许使用的组分索引集合.
        /// </param>
        /// <returns>
        ///     物种的非零组分计量均位于集合内时返回 true.
        /// </returns>
        private bool SpeciesUsesOnlyComponents(int speciesId, HashSet<int> activeComponents)
        {
            SpeciesInfo species = catalog.GetSpecies(speciesId);
            ReadOnlySpan<double> counts = species.ComponentCounts.Span;
            for (int component = 0; component < counts.Length; component++)
            {
                if (counts[component] > 0 && !activeComponents.Contains(component))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        ///     添加水的 Kw 与 pKw 常数条目.
        /// </summary>
        /// <param name="result">
        ///     输出常数列表.
        /// </param>
        /// <param name="seen">
        ///     已输出条目的去重集合.
        /// </param>
        /// <param name="pKw">
        ///     水的 pKw, 不可用时为 NaN.
        /// </param>
        private void AddWaterConstants(List<SubstanceConstantInfo> result, HashSet<string> seen, double pKw)
        {
            if (!logKw.HasValue)
            {
                result.Add(new SubstanceConstantInfo
                {
                    Kind = SubstanceConstantKind.Kw,
                    SpeciesId = -1,
                    Label = "Kw",
                    ValueText = MissingValue,
                    UnitText = string.Empty
                });
                result.Add(new SubstanceConstantInfo
                {
                    Kind = SubstanceConstantKind.Kw,
                    SpeciesId = -2,
                    Label = "pKw",
                    ValueText = MissingValue,
                    UnitText = string.Empty
                });
                return;
            }

            double kw = Math.Pow(10.0, logKw.Value);
            AddConstant
            (
                result,
                seen,
                new SubstanceConstantInfo
                {
                    Kind = SubstanceConstantKind.Kw,
                    SpeciesId = -1,
                    Label = "Kw",
                    ValueText = NumberFormatter.Format(kw),
                    UnitText = "无量纲"
                }
            );
            AddConstant
            (
                result,
                seen,
                new SubstanceConstantInfo
                {
                    Kind = SubstanceConstantKind.Kw,
                    SpeciesId = -2,
                    Label = "pKw",
                    ValueText = NumberFormatter.Format(pKw),
                    UnitText = "无量纲"
                }
            );
        }

        /// <summary>
        ///     添加一组 Ka 与 pKa 常数条目.
        /// </summary>
        /// <param name="result">
        ///     输出常数列表.
        /// </param>
        /// <param name="seen">
        ///     已输出条目的去重集合.
        /// </param>
        /// <param name="speciesId">
        ///     对应酸物种索引, 无对应物种时为 -1.
        /// </param>
        /// <param name="formulaText">
        ///     显示在标签中的化学式文本.
        /// </param>
        /// <param name="pKa">
        ///     酸解离常数的负对数; 不可用时为 null.
        /// </param>
        private void AddAcidPair(List<SubstanceConstantInfo> result, HashSet<string> seen, int speciesId, string formulaText, double? pKa)
        {
            // 由 pKa 换算 Ka = 10^(-pKa), 缺失时显示占位符.
            bool available = pKa.HasValue && double.IsFinite(pKa.Value);
            double ka = available ? Math.Pow(10.0, -pKa!.Value) : double.NaN;
            AddConstant
            (
                result,
                seen,
                new SubstanceConstantInfo
                {
                    Kind = SubstanceConstantKind.Ka,
                    SpeciesId = speciesId,
                    Label = "Ka (" + formulaText + ")",
                    ValueText = available ? NumberFormatter.Format(ka) : MissingValue,
                    UnitText = available ? "mol·L⁻¹" : string.Empty
                }
            );
            AddConstant
            (
                result,
                seen,
                new SubstanceConstantInfo
                {
                    Kind = SubstanceConstantKind.PKa,
                    SpeciesId = speciesId,
                    Label = "pKa (" + formulaText + ")",
                    ValueText = available ? NumberFormatter.Format(pKa!.Value) : MissingValue,
                    UnitText = available ? "无量纲" : string.Empty
                }
            );
        }

        /// <summary>
        ///     添加一组 Kb 与 pKb 常数条目.
        /// </summary>
        /// <param name="result">
        ///     输出常数列表.
        /// </param>
        /// <param name="seen">
        ///     已输出条目的去重集合.
        /// </param>
        /// <param name="speciesId">
        ///     对应碱物种索引, 无对应物种时为 -1.
        /// </param>
        /// <param name="formulaText">
        ///     显示在标签中的化学式文本.
        /// </param>
        /// <param name="conjugateAcidPKa">
        ///     共轭酸的 pKa; 不可用时为 null.
        /// </param>
        /// <param name="pKw">
        ///     水的 pKw, 不可用时为 NaN.
        /// </param>
        private void AddBasePair
        (
            List<SubstanceConstantInfo> result,
            HashSet<string> seen,
            int speciesId,
            string formulaText,
            double? conjugateAcidPKa,
            double pKw
        )
        {
            // 由共轭酸的 pKa 与 pKw 换算 pKb = pKw - pKa, 再换算 Kb = 10^(-pKb).
            bool available = conjugateAcidPKa.HasValue && double.IsFinite(conjugateAcidPKa.Value) && double.IsFinite(pKw);
            double pKb = available ? pKw - conjugateAcidPKa!.Value : double.NaN;
            double kb = available ? Math.Pow(10.0, -pKb) : double.NaN;
            AddConstant
            (
                result,
                seen,
                new SubstanceConstantInfo
                {
                    Kind = SubstanceConstantKind.Kb,
                    SpeciesId = speciesId,
                    Label = "Kb (" + formulaText + ")",
                    ValueText = available ? NumberFormatter.Format(kb) : MissingValue,
                    UnitText = available ? "mol·L⁻¹" : string.Empty
                }
            );
            AddConstant
            (
                result,
                seen,
                new SubstanceConstantInfo
                {
                    Kind = SubstanceConstantKind.PKb,
                    SpeciesId = speciesId,
                    Label = "pKb (" + formulaText + ")",
                    ValueText = available ? NumberFormatter.Format(pKb) : MissingValue,
                    UnitText = available ? "无量纲" : string.Empty
                }
            );
        }

        /// <summary>
        ///     按常数类型与物种索引去重后追加常数条目.
        /// </summary>
        /// <param name="result">
        ///     输出常数列表.
        /// </param>
        /// <param name="seen">
        ///     已输出条目的去重集合.
        /// </param>
        /// <param name="info">
        ///     待追加的常数条目.
        /// </param>
        private static void AddConstant(List<SubstanceConstantInfo> result, HashSet<string> seen, SubstanceConstantInfo info)
        {
            // 以“常数类型|物种索引”作为唯一键.
            string key = info.Kind.ToString() + "|" + info.SpeciesId.ToString(CultureInfo.InvariantCulture);
            if (seen.Add(key))
            {
                result.Add(info);
            }
        }

        /// <summary>
        ///     从化学目录反应中识别出的单质子酸解离反应记录.
        /// </summary>
        private sealed class AcidReaction
        {
            /// <summary>
            ///     构造酸解离反应记录.
            /// </summary>
            /// <param name="reaction">
            ///     目录中的原始反应信息.
            /// </param>
            /// <param name="acidSpeciesId">
            ///     酸物种索引.
            /// </param>
            /// <param name="conjugateSpeciesId">
            ///     共轭碱物种索引.
            /// </param>
            /// <param name="pKa">
            ///     酸解离常数的负对数.
            /// </param>
            internal AcidReaction(ReactionInfo reaction, int acidSpeciesId, int conjugateSpeciesId, double pKa)
            {
                Reaction = reaction;
                AcidSpeciesId = acidSpeciesId;
                ConjugateSpeciesId = conjugateSpeciesId;
                PKa = pKa;
            }

            /// <summary>
            ///     目录中的原始反应信息.
            /// </summary>
            internal ReactionInfo Reaction { get; }

            /// <summary>
            ///     酸物种索引.
            /// </summary>
            internal int AcidSpeciesId { get; }

            /// <summary>
            ///     共轭碱物种索引.
            /// </summary>
            internal int ConjugateSpeciesId { get; }

            /// <summary>
            ///     酸解离常数的负对数.
            /// </summary>
            internal double PKa { get; }
        }
    }
}
