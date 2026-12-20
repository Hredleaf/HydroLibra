using System;
using System.Collections.Generic;

namespace HydroLibra.Chemistry
{
    /// <summary>
    ///     物种相态.
    /// </summary>
    public enum SpeciesPhase
    {
        /// <summary>
        ///     溶剂.
        /// </summary>
        Solvent,

        /// <summary>
        ///     水溶液物种.
        /// </summary>
        Aqueous,

        /// <summary>
        ///     固相.
        /// </summary>
        Solid
    }

    /// <summary>
    ///     单个化学物种的不可变描述信息.
    /// </summary>
    public sealed class SpeciesInfo
    {
        private readonly double[] componentCounts;

        internal SpeciesInfo
        (
            int index,
            string id,
            string formula,
            string name,
            SpeciesPhase phase,
            int charge,
            double molarMassGramsPerMole,
            double apparentMolarVolumeLitersPerMole,
            double[] componentCounts,
            IReadOnlyDictionary<string, int> elements
        )
        {
            Index = index;
            Id = id;
            Key = id;
            Formula = formula;
            Name = name;
            Phase = phase;
            Charge = charge;
            MolarMassGramsPerMole = molarMassGramsPerMole;
            ApparentMolarVolumeLitersPerMole = apparentMolarVolumeLitersPerMole;
            this.componentCounts = componentCounts;
            Elements = elements;
        }

        /// <summary>
        ///     物种在目录中的整数索引.
        /// </summary>
        public int Index { get; }

        /// <summary>
        ///     物种标识字符串.
        /// </summary>
        public string Id { get; }

        /// <summary>
        ///     物种稳定键.
        /// </summary>
        public string Key { get; }

        /// <summary>
        ///     普通化学式字符串.
        /// </summary>
        public string Formula { get; }

        /// <summary>
        ///     中文名称.
        /// </summary>
        public string Name { get; }

        /// <summary>
        ///     相态.
        /// </summary>
        public SpeciesPhase Phase { get; }

        /// <summary>
        ///     形式电荷.
        /// </summary>
        public int Charge { get; }

        /// <summary>
        ///     摩尔质量, 单位 g/mol.
        /// </summary>
        public double MolarMassGramsPerMole { get; }

        /// <summary>
        ///     25 °C 近似表观摩尔体积, 单位 L/mol.
        /// </summary>
        public double ApparentMolarVolumeLitersPerMole { get; }

        /// <summary>
        ///     组分池计数向量, 长度等于组分总数.
        /// </summary>
        public ReadOnlyMemory<double> ComponentCounts => componentCounts;

        /// <summary>
        ///     各元素的原子计数.
        /// </summary>
        public IReadOnlyDictionary<string, int> Elements { get; }

        internal double[] ComponentCountsArray => componentCounts;
    }
}
