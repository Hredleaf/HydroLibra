using System;

namespace HydroLibra.Chemistry
{
    /// <summary>
    ///     由阳离子与阴离子按电荷守恒配对得到的电中性物质.
    /// </summary>
    public sealed class NeutralSubstance
    {
        private readonly double[] componentCounts;

        internal NeutralSubstance
        (
            string key,
            string formula,
            int cationSpeciesId,
            int anionSpeciesId,
            int cationCount,
            int anionCount,
            bool isWater,
            double molarMassGramsPerMole,
            double soluteMolarVolumeLitersPerMole,
            double[] componentCounts
        )
        {
            Key = key;
            Formula = formula;
            CationSpeciesId = cationSpeciesId;
            AnionSpeciesId = anionSpeciesId;
            CationCount = cationCount;
            AnionCount = anionCount;
            IsWater = isWater;
            MolarMassGramsPerMole = molarMassGramsPerMole;
            SoluteMolarVolumeLitersPerMole = soluteMolarVolumeLitersPerMole;
            this.componentCounts = componentCounts;
        }

        /// <summary>
        ///     稳定且唯一的配对键.
        /// </summary>
        public string Key { get; }

        /// <summary>
        ///     化学式展示字符串.
        /// </summary>
        public string Formula { get; }

        /// <summary>
        ///     阳离子物种索引.
        /// </summary>
        public int CationSpeciesId { get; }

        /// <summary>
        ///     阴离子物种索引.
        /// </summary>
        public int AnionSpeciesId { get; }

        /// <summary>
        ///     每份中性物质所含阳离子个数.
        /// </summary>
        public int CationCount { get; }

        /// <summary>
        ///     每份中性物质所含阴离子个数.
        /// </summary>
        public int AnionCount { get; }

        /// <summary>
        ///     是否为水.
        /// </summary>
        public bool IsWater { get; }

        /// <summary>
        ///     摩尔质量, 单位 g/mol.
        /// </summary>
        public double MolarMassGramsPerMole { get; }

        /// <summary>
        ///     每份中性物质对应离子的表观摩尔体积之和, 单位 L/mol.
        /// </summary>
        public double SoluteMolarVolumeLitersPerMole { get; }

        /// <summary>
        ///     组分计数向量, 长度等于组分总数.
        /// </summary>
        public ReadOnlyMemory<double> ComponentCounts => componentCounts;

        /// <summary>
        ///     获取指定组分的计数.
        /// </summary>
        /// <param name="componentIndex">
        ///     组分索引.
        /// </param>
        /// <returns>
        ///     组分计数.
        /// </returns>
        public double GetComponentMoles(int componentIndex)
        {
            return componentCounts[componentIndex];
        }

        internal double[] ComponentCountsArray => componentCounts;
    }
}
