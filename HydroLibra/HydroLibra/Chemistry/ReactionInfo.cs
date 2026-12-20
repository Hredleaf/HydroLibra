using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace HydroLibra.Chemistry
{
    /// <summary>
    ///     反应中的物种项, 包含物种索引与化学计量系数.
    /// </summary>
    public readonly struct ReactionTerm
    {
        /// <summary>
        ///     构造反应项.
        /// </summary>
        /// <param name="speciesId">
        ///     物种索引.
        /// </param>
        /// <param name="count">
        ///     化学计量系数.
        /// </param>
        public ReactionTerm(int speciesId, int count)
        {
            SpeciesId = speciesId;
            Count = count;
        }

        /// <summary>
        ///     物种索引.
        /// </summary>
        public int SpeciesId { get; }

        /// <summary>
        ///     化学计量系数.
        /// </summary>
        public int Count { get; }
    }

    /// <summary>
    ///     化学反应信息.
    /// </summary>
    public sealed class ReactionInfo
    {
        internal ReactionInfo
        (
            string id,
            double logK,
            int[] reactantSpeciesIds,
            int[] reactantCounts,
            int[] productSpeciesIds,
            int[] productCounts,
            double[] netStoichiometry,
            int solidSpeciesId
        )
        {
            Id = id;
            Key = id;
            LogK = logK;
            ReactantSpeciesIds = reactantSpeciesIds;
            ReactantCounts = reactantCounts;
            ProductSpeciesIds = productSpeciesIds;
            ProductCounts = productCounts;
            netStoichiometryArray = netStoichiometry;
            SolidSpeciesId = solidSpeciesId;
            ReactionTerm[] reactantTerms = new ReactionTerm[reactantSpeciesIds.Length];
            for (int index = 0; index < reactantSpeciesIds.Length; index++)
            {
                reactantTerms[index] = new ReactionTerm(reactantSpeciesIds[index], reactantCounts[index]);
            }

            ReactionTerm[] productTerms = new ReactionTerm[productSpeciesIds.Length];
            for (int index = 0; index < productSpeciesIds.Length; index++)
            {
                productTerms[index] = new ReactionTerm(productSpeciesIds[index], productCounts[index]);
            }

            Reactants = new ReadOnlyCollection<ReactionTerm>(reactantTerms);
            Products = new ReadOnlyCollection<ReactionTerm>(productTerms);
        }

        private readonly double[] netStoichiometryArray;

        /// <summary>
        ///     反应物项列表, 包含物种索引与系数.
        /// </summary>
        public IReadOnlyList<ReactionTerm> Reactants { get; }

        /// <summary>
        ///     产物项列表, 包含物种索引与系数.
        /// </summary>
        public IReadOnlyList<ReactionTerm> Products { get; }

        /// <summary>
        ///     反应标识字符串.
        /// </summary>
        public string Id { get; }

        /// <summary>
        ///     反应稳定键.
        /// </summary>
        public string Key { get; }

        /// <summary>
        ///     书写方向的以 10 为底平衡常数对数.
        /// </summary>
        public double LogK { get; }

        /// <summary>
        ///     反应物物种索引.
        /// </summary>
        public int[] ReactantSpeciesIds { get; }

        /// <summary>
        ///     反应物系数.
        /// </summary>
        public int[] ReactantCounts { get; }

        /// <summary>
        ///     产物物种索引.
        /// </summary>
        public int[] ProductSpeciesIds { get; }

        /// <summary>
        ///     产物系数.
        /// </summary>
        public int[] ProductCounts { get; }

        /// <summary>
        ///     是否为固相溶解反应.
        /// </summary>
        public bool IsSolidDissolution => SolidSpeciesId >= 0;

        /// <summary>
        ///     若为固相溶解反应, 对应固相物种索引; 否则为 -1.
        /// </summary>
        public int SolidSpeciesId { get; }

        /// <summary>
        ///     产物减反应物的净计量向量, 长度等于物种总数.
        /// </summary>
        public ReadOnlyMemory<double> NetStoichiometry => netStoichiometryArray;

        internal double[] NetStoichiometryArray => netStoichiometryArray;
    }
}
