using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace HydroLibra.Chemistry
{
    /// <summary>
    ///     编译后的不可变化学目录.
    /// </summary>
    public sealed class ChemicalCatalog
    {
        private readonly SpeciesInfo[] speciesArray;
        private readonly ComponentInfo[] componentArray;
        private readonly ReactionInfo[] reactionArray;
        private readonly Dictionary<string, int> speciesIdMap;
        private readonly int[] cationSpeciesIds;
        private readonly int[] anionSpeciesIds;
        private readonly int[] aqueousSpeciesIds;
        private readonly int[] solidSpeciesIds;
        private readonly int[] solidDissolutionReactionIds;
        private readonly ConcurrentDictionary<ulong, CompiledSubsystem> subsystemCache;

        internal ChemicalCatalog
        (
            SpeciesInfo[] species,
            ComponentInfo[] components,
            ReactionInfo[] reactions,
            int solventSpeciesId,
            int[] solidDissolutionReactionIds,
            int protonSpeciesId,
            int hydroxideSpeciesId
        )
        {
            speciesArray = species;
            componentArray = components;
            reactionArray = reactions;
            SolventSpeciesId = solventSpeciesId;
            this.solidDissolutionReactionIds = solidDissolutionReactionIds;
            ProtonSpeciesId = protonSpeciesId;
            HydroxideSpeciesId = hydroxideSpeciesId;
            speciesIdMap = new Dictionary<string, int>(species.Length, StringComparer.OrdinalIgnoreCase);
            List<int> cations = new List<int>();
            List<int> anions = new List<int>();
            List<int> aqueous = new List<int>();
            List<int> solids = new List<int>();
            for (int index = 0; index < species.Length; index++)
            {
                SpeciesInfo info = species[index];
                speciesIdMap[info.Id] = index;
                if (info.Phase == SpeciesPhase.Aqueous)
                {
                    aqueous.Add(index);
                    if (info.Charge > 0)
                    {
                        cations.Add(index);
                    }
                    else if (info.Charge < 0)
                    {
                        anions.Add(index);
                    }
                }
                else if (info.Phase == SpeciesPhase.Solid)
                {
                    solids.Add(index);
                }
            }

            cationSpeciesIds = cations.ToArray();
            anionSpeciesIds = anions.ToArray();
            aqueousSpeciesIds = aqueous.ToArray();
            solidSpeciesIds = solids.ToArray();
            subsystemCache = new ConcurrentDictionary<ulong, CompiledSubsystem>();
        }

        /// <summary>
        ///     读取程序集内嵌的默认化学目录.
        /// </summary>
        /// <returns>
        ///     编译后的化学目录.
        /// </returns>
        public static ChemicalCatalog LoadDefault()
        {
            Assembly assembly = typeof(ChemicalCatalog).Assembly;
            string? resourceName = null;
            foreach (string candidate in assembly.GetManifestResourceNames())
            {
                if (candidate.EndsWith("chemistry.json", StringComparison.OrdinalIgnoreCase))
                {
                    resourceName = candidate;
                    break;
                }
            }

            if (resourceName == null)
            {
                throw new InvalidDataException("未找到内嵌的化学数据资源 chemistry.json.");
            }

            using Stream stream = assembly.GetManifestResourceStream(resourceName) ?? throw new InvalidDataException("无法打开内嵌的化学数据资源.");
            using StreamReader reader = new StreamReader(stream, System.Text.Encoding.UTF8);
            string json = reader.ReadToEnd();
            return Parse(json);
        }

        /// <summary>
        ///     从 JSON 字符串解析并校验化学目录.
        /// </summary>
        /// <param name="json">
        ///     化学数据 JSON.
        /// </param>
        /// <returns>
        ///     编译后的化学目录.
        /// </returns>
        public static ChemicalCatalog Parse(string json)
        {
            return ChemicalDataLoader.Parse(json);
        }

        /// <summary>
        ///     物种总数.
        /// </summary>
        public int SpeciesCount => speciesArray.Length;

        /// <summary>
        ///     组分总数.
        /// </summary>
        public int ComponentCount => componentArray.Length;

        /// <summary>
        ///     反应总数.
        /// </summary>
        public int ReactionCount => reactionArray.Length;

        /// <summary>
        ///     溶剂物种索引.
        /// </summary>
        public int SolventSpeciesId { get; }

        /// <summary>
        ///     氢离子物种索引, 若不存在则为 -1.
        /// </summary>
        public int ProtonSpeciesId { get; }

        /// <summary>
        ///     氢氧根离子物种索引, 若不存在则为 -1.
        /// </summary>
        public int HydroxideSpeciesId { get; }

        /// <summary>
        ///     全部物种信息.
        /// </summary>
        public IReadOnlyList<SpeciesInfo> Species => speciesArray;

        /// <summary>
        ///     全部组分信息.
        /// </summary>
        public IReadOnlyList<ComponentInfo> Components => componentArray;

        /// <summary>
        ///     全部反应信息.
        /// </summary>
        public IReadOnlyList<ReactionInfo> Reactions => reactionArray;

        /// <summary>
        ///     水溶液阳离子物种索引列表.
        /// </summary>
        public IReadOnlyList<int> CationSpeciesIds => cationSpeciesIds;

        /// <summary>
        ///     水溶液阴离子物种索引列表.
        /// </summary>
        public IReadOnlyList<int> AnionSpeciesIds => anionSpeciesIds;

        /// <summary>
        ///     水溶液非溶剂物种索引列表.
        /// </summary>
        public IReadOnlyList<int> AqueousSpeciesIds => aqueousSpeciesIds;

        /// <summary>
        ///     固相物种索引列表.
        /// </summary>
        public IReadOnlyList<int> SolidSpeciesIds => solidSpeciesIds;

        /// <summary>
        ///     按索引获取物种信息.
        /// </summary>
        /// <param name="speciesId">
        ///     物种索引.
        /// </param>
        /// <returns>
        ///     物种信息.
        /// </returns>
        public SpeciesInfo GetSpecies(int speciesId)
        {
            if (speciesId < 0 || speciesId >= speciesArray.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(speciesId), "物种索引超出范围.");
            }

            return speciesArray[speciesId];
        }

        /// <summary>
        ///     按标识字符串查找物种索引.
        /// </summary>
        /// <param name="speciesKey">
        ///     物种标识字符串.
        /// </param>
        /// <param name="speciesId">
        ///     找到时返回物种索引, 否则返回 -1.
        /// </param>
        /// <returns>
        ///     是否找到.
        /// </returns>
        public bool TryGetSpeciesId(string speciesKey, out int speciesId)
        {
            if (speciesKey == null)
            {
                speciesId = -1;
                return false;
            }

            if (speciesIdMap.TryGetValue(speciesKey, out speciesId))
            {
                return true;
            }

            speciesId = -1;
            return false;
        }

        /// <summary>
        ///     按电荷守恒配对任意水溶液阳离子与阴离子.
        /// </summary>
        /// <param name="cationSpeciesId">
        ///     阳离子物种索引.
        /// </param>
        /// <param name="anionSpeciesId">
        ///     阴离子物种索引.
        /// </param>
        /// <returns>
        ///     中性物质.
        /// </returns>
        public NeutralSubstance CreateNeutralSubstance(int cationSpeciesId, int anionSpeciesId)
        {
            return NeutralSubstanceFactory.Create(this, cationSpeciesId, anionSpeciesId);
        }

        internal SpeciesInfo[] SpeciesArray => speciesArray;

        internal ReactionInfo[] ReactionArray => reactionArray;

        internal int[] AqueousSpeciesIdArray => aqueousSpeciesIds;

        internal int[] SolidSpeciesIdArray => solidSpeciesIds;

        internal int[] SolidDissolutionReactionIdArray => solidDissolutionReactionIds;

        internal CompiledSubsystem GetSubsystem(ulong mask)
        {
            if (subsystemCache.TryGetValue(mask, out CompiledSubsystem? subsystem))
            {
                return subsystem;
            }

            CompiledSubsystem created = CompiledSubsystem.Build(this, mask);
            CompiledSubsystem? stored = subsystemCache.GetOrAdd(mask, created);
            return stored;
        }

        internal bool IsWaterElementComposition(Dictionary<string, int> elements)
        {
            return ElementMapsEqual(elements, speciesArray[SolventSpeciesId].Elements);
        }

        internal SpeciesInfo? FindNeutralSpeciesByElements(Dictionary<string, int> elements)
        {
            SpeciesInfo? solidMatch = null;
            for (int index = 0; index < speciesArray.Length; index++)
            {
                SpeciesInfo candidate = speciesArray[index];
                if (candidate.Charge != 0)
                {
                    continue;
                }

                if (!ElementMapsEqual(elements, candidate.Elements))
                {
                    continue;
                }

                if (candidate.Phase != SpeciesPhase.Solid)
                {
                    return candidate;
                }

                solidMatch ??= candidate;
            }

            return solidMatch;
        }

        internal static bool ElementMapsEqual(IReadOnlyDictionary<string, int> left, IReadOnlyDictionary<string, int> right)
        {
            if (left.Count != right.Count)
            {
                return false;
            }

            foreach (KeyValuePair<string, int> pair in left)
            {
                if (!right.TryGetValue(pair.Key, out int value) || value != pair.Value)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
