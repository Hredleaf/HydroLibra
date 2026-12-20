using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace HydroLibra.Chemistry
{
    /// <summary>
    ///     活跃组分掩码对应的已编译反应子系统.
    /// </summary>
    /// <remarks>
    ///     预先整理活跃组分、水溶液物种、固相候选、独立反应基与固相溶解反应, 供平衡求解器按掩码复用.
    /// </remarks>
    internal sealed class CompiledSubsystem
    {
        /// <summary>
        ///     构造空的已编译子系统.
        /// </summary>
        private CompiledSubsystem()
        {
        }

        /// <summary>
        ///     构造子系统时使用的活跃组分位掩码.
        /// </summary>
        internal ulong Mask { get; private set; }

        /// <summary>
        ///     活跃组分数量.
        /// </summary>
        internal int ActiveComponentCount { get; private set; }

        /// <summary>
        ///     活跃水溶液物种数量.
        /// </summary>
        internal int ActiveSpeciesCount { get; private set; }

        /// <summary>
        ///     活跃固相候选数量.
        /// </summary>
        internal int ActiveSolidCount { get; private set; }

        /// <summary>
        ///     独立水溶液反应基数量.
        /// </summary>
        internal int IndependentReactionCount { get; private set; }

        /// <summary>
        ///     活跃组分在化学目录中的物理索引.
        /// </summary>
        internal int[] ActiveComponentIndices { get; private set; } = Array.Empty<int>();

        /// <summary>
        ///     活跃水溶液物种在化学目录中的物理索引.
        /// </summary>
        internal int[] ActiveSpeciesIndices { get; private set; } = Array.Empty<int>();

        /// <summary>
        ///     活跃固相物种在化学目录中的物理索引.
        /// </summary>
        internal int[] ActiveSolidSpeciesIndices { get; private set; } = Array.Empty<int>();

        /// <summary>
        ///     物种物理索引到活跃水溶液物种局部索引的映射, 非活跃物种对应 -1.
        /// </summary>
        internal int[] SpeciesToActiveIndex { get; private set; } = Array.Empty<int>();

        /// <summary>
        ///     活跃组分对活跃物种的计量系数矩阵, 行优先, 维度为活跃组分数与活跃物种数之积.
        /// </summary>
        internal double[] SpeciesComponents { get; private set; } = Array.Empty<double>();

        /// <summary>
        ///     活跃固相对活跃组分的计量系数矩阵, 行优先, 维度为活跃固相数与活跃组分数之积.
        /// </summary>
        internal double[] SolidComponents { get; private set; } = Array.Empty<double>();

        /// <summary>
        ///     独立反应基的净计量系数矩阵, 行优先, 维度为独立反应数与活跃物种数之积.
        /// </summary>
        internal double[] BasisStoichiometry { get; private set; } = Array.Empty<double>();

        /// <summary>
        ///     独立反应基的自然对数平衡常数.
        /// </summary>
        internal double[] BasisNaturalLogK { get; private set; } = Array.Empty<double>();

        /// <summary>
        ///     各活跃固相溶解反应对活跃物种的净计量系数矩阵, 行优先, 维度为活跃固相数与活跃物种数之积.
        /// </summary>
        internal double[] SolidStoichiometry { get; private set; } = Array.Empty<double>();

        /// <summary>
        ///     各活跃固相溶解反应的自然对数平衡常数.
        /// </summary>
        internal double[] SolidNaturalLogK { get; private set; } = Array.Empty<double>();

        /// <summary>
        ///     根据活跃组分位掩码编译并校验反应子系统.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        /// <param name="mask">
        ///     活跃组分位掩码, 第 N 位表示第 N 个组分是否活跃.
        /// </param>
        /// <returns>
        ///     编译完成的子系统.
        /// </returns>
        internal static CompiledSubsystem Build(ChemicalCatalog catalog, ulong mask)
        {
            // 收集位掩码标记的活跃组分.
            List<int> activeComponents = new List<int>();
            for (int component = 0; component < catalog.ComponentCount; component++)
            {
                if ((mask & (1UL << component)) != 0)
                {
                    activeComponents.Add(component);
                }
            }

            int activeComponentCount = activeComponents.Count;
            SpeciesInfo[] species = catalog.SpeciesArray;
            int speciesCount = species.Length;
            int[] speciesToActive = new int[speciesCount];
            for (int index = 0; index < speciesToActive.Length; index++)
            {
                speciesToActive[index] = -1;
            }

            // 选取仅由活跃组分构成的水溶液物种与固相候选.
            List<int> activeSpecies = new List<int>();
            int[] aqueousIds = catalog.AqueousSpeciesIdArray;
            for (int index = 0; index < aqueousIds.Length; index++)
            {
                int speciesId = aqueousIds[index];
                if (IsComponentSubset(species[speciesId].ComponentCountsArray, mask))
                {
                    speciesToActive[speciesId] = activeSpecies.Count;
                    activeSpecies.Add(speciesId);
                }
            }

            List<int> activeSolids = new List<int>();
            int[] solidIds = catalog.SolidSpeciesIdArray;
            for (int index = 0; index < solidIds.Length; index++)
            {
                int speciesId = solidIds[index];
                if (IsComponentSubset(species[speciesId].ComponentCountsArray, mask))
                {
                    activeSolids.Add(speciesId);
                }
            }

            // 构建组分守恒矩阵, 末行追加电荷守恒约束.
            int activeSpeciesCount = activeSpecies.Count;
            int activeSolidCount = activeSolids.Count;
            double[] componentMatrix = new double[(activeComponentCount + 1) * activeSpeciesCount];
            for (int componentIndex = 0; componentIndex < activeComponentCount; componentIndex++)
            {
                int physicalComponent = activeComponents[componentIndex];
                int rowOffset = componentIndex * activeSpeciesCount;
                for (int speciesIndex = 0; speciesIndex < activeSpeciesCount; speciesIndex++)
                {
                    int physicalSpecies = activeSpecies[speciesIndex];
                    componentMatrix[rowOffset + speciesIndex] = species[physicalSpecies].ComponentCountsArray[physicalComponent];
                }
            }

            int chargeRowOffset = activeComponentCount * activeSpeciesCount;
            for (int speciesIndex = 0; speciesIndex < activeSpeciesCount; speciesIndex++)
            {
                int physicalSpecies = activeSpecies[speciesIndex];
                componentMatrix[chargeRowOffset + speciesIndex] = species[physicalSpecies].Charge;
            }

            // 守恒矩阵的秩决定独立反应数: 独立反应数 = 活跃物种数 - 约束秩.
            int rank = ComputeRank(componentMatrix, activeComponentCount + 1, activeSpeciesCount);
            int expectedIndependentReactions = activeSpeciesCount - rank;
            if (expectedIndependentReactions < 0)
            {
                throw new InvalidDataException("活跃水溶液子系统的守恒矩阵秩异常.");
            }

            // 逐条扫描候选反应, 以增量行阶梯消元挑选线性无关的独立反应基.
            List<double[]> echelonRows = new List<double[]>();
            List<double> echelonLogKs = new List<double>();
            List<int> echelonPivots = new List<int>();
            List<double[]> selectedRows = new List<double[]>();
            List<double> selectedLogKs = new List<double>();
            const double ln10 = 2.30258509299404568402;
            ReactionInfo[] reactions = catalog.ReactionArray;
            for (int reactionIndex = 0; reactionIndex < reactions.Length; reactionIndex++)
            {
                ReactionInfo reaction = reactions[reactionIndex];
                if (reaction.IsSolidDissolution)
                {
                    continue;
                }

                if (!IsAqueousReactionActive(reaction, species, speciesToActive))
                {
                    continue;
                }

                // 将反应净计量向量映射到活跃物种空间并换算自然对数平衡常数.
                double[] originalVector = new double[activeSpeciesCount];
                for (int activeIndex = 0; activeIndex < activeSpeciesCount; activeIndex++)
                {
                    int physicalSpecies = activeSpecies[activeIndex];
                    originalVector[activeIndex] = reaction.NetStoichiometryArray[physicalSpecies];
                }

                // 用已选行阶梯基消去当前反应向量, 同步消去 lnK 以便检测矛盾.
                double originalLnK = ln10 * reaction.LogK;
                double[] workVector = (double[])originalVector.Clone();
                double workLnK = originalLnK;
                for (int basisIndex = 0; basisIndex < echelonRows.Count; basisIndex++)
                {
                    int pivot = echelonPivots[basisIndex];
                    double factor = workVector[pivot];
                    if (factor == 0)
                    {
                        continue;
                    }

                    double[] row = echelonRows[basisIndex];
                    for (int column = pivot; column < activeSpeciesCount; column++)
                    {
                        workVector[column] -= factor * row[column];
                    }

                    workLnK -= factor * echelonLogKs[basisIndex];
                }

                // 寻找消元后的新主元; 无主元说明当前反应与已选基线性相关.
                int newPivot = -1;
                for (int column = 0; column < activeSpeciesCount; column++)
                {
                    if (Math.Abs(workVector[column]) > 1e-9)
                    {
                        newPivot = column;
                        break;
                    }
                }

                if (newPivot < 0)
                {
                    // 线性相关反应的 lnK 必须与组合结果一致, 否则化学数据自相矛盾.
                    double tolerance = 1e-6 * Math.Max(1.0, Math.Abs(originalLnK));
                    if (Math.Abs(workLnK) > tolerance)
                    {
                        throw new InvalidDataException(
                            "反应 " + reaction.Id + " 与独立反应集合线性相关但 logK 不一致: 残差 " + workLnK.ToString("G12", CultureInfo.InvariantCulture) + ".");
                    }

                    continue;
                }

                // 归一化主元, 并按主元位置保持行阶梯顺序插入基集合.
                double pivotValue = workVector[newPivot];
                double inverse = 1.0 / pivotValue;
                for (int column = newPivot; column < activeSpeciesCount; column++)
                {
                    workVector[column] *= inverse;
                }

                workLnK *= inverse;
                int insertIndex = 0;
                while (insertIndex < echelonPivots.Count && echelonPivots[insertIndex] < newPivot)
                {
                    insertIndex++;
                }

                echelonRows.Insert(insertIndex, workVector);
                echelonLogKs.Insert(insertIndex, workLnK);
                echelonPivots.Insert(insertIndex, newPivot);
                selectedRows.Add(originalVector);
                selectedLogKs.Add(originalLnK);
            }

            // 校验独立反应基数量与守恒矩阵期望一致, 保证反应体系闭合.
            int independentReactionCount = selectedRows.Count;
            if (independentReactionCount != expectedIndependentReactions)
            {
                throw new InvalidDataException(
                    "活跃子系统反应不闭合: 期望独立反应数 " + expectedIndependentReactions.ToString(CultureInfo.InvariantCulture) + ", 实际 " + independentReactionCount.ToString(CultureInfo.InvariantCulture) + ".");
            }

            int reactionCount = independentReactionCount;
            double[] basisStoichiometry = new double[reactionCount * activeSpeciesCount];
            double[] basisNaturalLogK = new double[reactionCount];
            for (int reactionIndex = 0; reactionIndex < reactionCount; reactionIndex++)
            {
                double[] row = selectedRows[reactionIndex];
                Array.Copy(row, 0, basisStoichiometry, reactionIndex * activeSpeciesCount, activeSpeciesCount);
                basisNaturalLogK[reactionIndex] = selectedLogKs[reactionIndex];
            }

            // 打包活跃物种组分矩阵、固相组分矩阵与固相溶解反应数据.
            double[] speciesComponents = new double[activeComponentCount * activeSpeciesCount];
            for (int componentIndex = 0; componentIndex < activeComponentCount; componentIndex++)
            {
                for (int speciesIndex = 0; speciesIndex < activeSpeciesCount; speciesIndex++)
                {
                    speciesComponents[componentIndex * activeSpeciesCount + speciesIndex] = componentMatrix[componentIndex * activeSpeciesCount + speciesIndex];
                }
            }

            double[] solidComponents = new double[activeSolidCount * activeComponentCount];
            for (int solidIndex = 0; solidIndex < activeSolidCount; solidIndex++)
            {
                SpeciesInfo solidSpecies = species[activeSolids[solidIndex]];
                for (int componentIndex = 0; componentIndex < activeComponentCount; componentIndex++)
                {
                    solidComponents[solidIndex * activeComponentCount + componentIndex] =
                        solidSpecies.ComponentCountsArray[activeComponents[componentIndex]];
                }
            }

            // 查找每个活跃固相的溶解反应, 记录计量向量与自然对数平衡常数.
            double[] solidStoichiometry = new double[activeSolidCount * activeSpeciesCount];
            double[] solidNaturalLogK = new double[activeSolidCount];
            for (int solidIndex = 0; solidIndex < activeSolidCount; solidIndex++)
            {
                int physicalSolid = activeSolids[solidIndex];
                int reactionIndex = catalog.SolidDissolutionReactionIdArray[physicalSolid];
                if (reactionIndex < 0)
                {
                    throw new InvalidDataException("固相物种 " + species[physicalSolid].Id + " 缺少溶解反应.");
                }

                ReactionInfo reaction = reactions[reactionIndex];
                solidNaturalLogK[solidIndex] = ln10 * reaction.LogK;
                for (int activeIndex = 0; activeIndex < activeSpeciesCount; activeIndex++)
                {
                    int physicalSpecies = activeSpecies[activeIndex];
                    solidStoichiometry[solidIndex * activeSpeciesCount + activeIndex] = reaction.NetStoichiometryArray[physicalSpecies];
                }
            }

            return new CompiledSubsystem
            {
                Mask = mask,
                ActiveComponentCount = activeComponentCount,
                ActiveSpeciesCount = activeSpeciesCount,
                ActiveSolidCount = activeSolidCount,
                IndependentReactionCount = independentReactionCount,
                ActiveComponentIndices = activeComponents.ToArray(),
                ActiveSpeciesIndices = activeSpecies.ToArray(),
                ActiveSolidSpeciesIndices = activeSolids.ToArray(),
                SpeciesToActiveIndex = speciesToActive,
                SpeciesComponents = speciesComponents,
                SolidComponents = solidComponents,
                BasisStoichiometry = basisStoichiometry,
                BasisNaturalLogK = basisNaturalLogK,
                SolidStoichiometry = solidStoichiometry,
                SolidNaturalLogK = solidNaturalLogK
            };
        }

        /// <summary>
        ///     判断物种的组分组成是否完全包含在活跃组分位掩码内.
        /// </summary>
        /// <param name="componentCounts">
        ///     物种对各组分的计量系数.
        /// </param>
        /// <param name="mask">
        ///     活跃组分位掩码.
        /// </param>
        /// <returns>
        ///     物种只使用活跃组分时返回 true.
        /// </returns>
        private static bool IsComponentSubset(double[] componentCounts, ulong mask)
        {
            for (int component = 0; component < componentCounts.Length; component++)
            {
                if (componentCounts[component] != 0 && (mask & (1UL << component)) == 0)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        ///     判断反应涉及的水溶液物种是否全部属于活跃水溶液物种.
        /// </summary>
        /// <param name="reaction">
        ///     待检查的反应.
        /// </param>
        /// <param name="species">
        ///     化学目录中的全部物种.
        /// </param>
        /// <param name="speciesToActive">
        ///     物种物理索引到活跃水溶液物种局部索引的映射.
        /// </param>
        /// <returns>
        ///     反应物与产物中的水溶液物种均活跃时返回 true.
        /// </returns>
        private static bool IsAqueousReactionActive(ReactionInfo reaction, SpeciesInfo[] species, int[] speciesToActive)
        {
            for (int index = 0; index < reaction.ReactantSpeciesIds.Length; index++)
            {
                int speciesId = reaction.ReactantSpeciesIds[index];
                SpeciesPhase phase = species[speciesId].Phase;
                if (phase == SpeciesPhase.Aqueous && speciesToActive[speciesId] < 0)
                {
                    return false;
                }
            }

            for (int index = 0; index < reaction.ProductSpeciesIds.Length; index++)
            {
                int speciesId = reaction.ProductSpeciesIds[index];
                SpeciesPhase phase = species[speciesId].Phase;
                if (phase == SpeciesPhase.Aqueous && speciesToActive[speciesId] < 0)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        ///     以列主元高斯消元计算行优先矩阵的数值秩.
        /// </summary>
        /// <param name="matrix">
        ///     待求秩的矩阵, 按行优先存储.
        /// </param>
        /// <param name="rowCount">
        ///     矩阵行数.
        /// </param>
        /// <param name="columnCount">
        ///     矩阵列数.
        /// </param>
        /// <returns>
        ///     矩阵的数值秩.
        /// </returns>
        private static int ComputeRank(double[] matrix, int rowCount, int columnCount)
        {
            if (rowCount == 0 || columnCount == 0)
            {
                return 0;
            }

            double[] work = (double[])matrix.Clone();
            int rank = 0;
            int pivotRow = 0;
            for (int column = 0; column < columnCount && pivotRow < rowCount; column++)
            {
                int bestRow = -1;
                double bestMagnitude = 1e-10;
                for (int row = pivotRow; row < rowCount; row++)
                {
                    double magnitude = Math.Abs(work[row * columnCount + column]);
                    if (magnitude > bestMagnitude)
                    {
                        bestMagnitude = magnitude;
                        bestRow = row;
                    }
                }

                if (bestRow < 0)
                {
                    continue;
                }

                if (bestRow != pivotRow)
                {
                    for (int c = 0; c < columnCount; c++)
                    {
                        double temporary = work[pivotRow * columnCount + c];
                        work[pivotRow * columnCount + c] = work[bestRow * columnCount + c];
                        work[bestRow * columnCount + c] = temporary;
                    }
                }

                double pivot = work[pivotRow * columnCount + column];
                for (int row = pivotRow + 1; row < rowCount; row++)
                {
                    double factor = work[row * columnCount + column] / pivot;
                    if (factor == 0)
                    {
                        continue;
                    }

                    for (int c = column; c < columnCount; c++)
                    {
                        work[row * columnCount + c] -= factor * work[pivotRow * columnCount + c];
                    }
                }

                pivotRow++;
                rank++;
            }

            return rank;
        }
    }
}
