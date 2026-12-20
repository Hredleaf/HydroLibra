using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace HydroLibra.Chemistry
{
    /// <summary>
    ///     化学目录 JSON 数据解析与校验.
    /// </summary>
    public static class ChemicalDataLoader
    {
        /// <summary>
        ///     读取内嵌默认化学目录.
        /// </summary>
        /// <returns>
        ///     化学目录.
        /// </returns>
        public static ChemicalCatalog LoadDefault()
        {
            return ChemicalCatalog.LoadDefault();
        }

        /// <summary>
        ///     解析并校验化学目录 JSON.
        /// </summary>
        /// <param name="json">
        ///     化学数据 JSON 字符串.
        /// </param>
        /// <returns>
        ///     化学目录.
        /// </returns>
        public static ChemicalCatalog Parse(string json)
        {
            if (json == null)
            {
                throw new InvalidDataException("化学数据 JSON 不能为空.");
            }

            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(json);
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException("化学数据 JSON 格式错误: " + exception.Message, exception);
            }

            using (document)
            {
                // 校验根节点类型、数据版本与固定热力学温度.
                JsonElement root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    throw new InvalidDataException("化学数据根节点必须是对象.");
                }

                int schemaVersion = GetInt(root, "schemaVersion", "根节点");
                if (schemaVersion != 1)
                {
                    throw new InvalidDataException("不支持的化学数据 schemaVersion: " + schemaVersion.ToString(CultureInfo.InvariantCulture));
                }

                double temperatureKelvin = GetDouble(root, "temperatureKelvin", "根节点");
                if (Math.Abs(temperatureKelvin - 298.15) > 1e-6)
                {
                    throw new InvalidDataException("化学数据温度必须固定为 298.15 K.");
                }

                // 依次解析元素、组分、物种与反应, 建立目录索引映射.
                Dictionary<string, double> elements = ParseElements(root);
                List<string> componentIds = ParseComponents(root, out Dictionary<string, int> componentIndexMap);
                int componentCount = componentIds.Count;
                List<SpeciesInfo> speciesList = ParseSpecies(root, elements, componentIndexMap, componentCount);
                SpeciesInfo[] speciesArray = speciesList.ToArray();
                Dictionary<string, int> speciesIndexMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (int index = 0; index < speciesArray.Length; index++)
                {
                    speciesIndexMap[speciesArray[index].Id] = index;
                }

                int[] solidDissolutionReactionIds = new int[speciesArray.Length];
                for (int index = 0; index < solidDissolutionReactionIds.Length; index++)
                {
                    solidDissolutionReactionIds[index] = -1;
                }

                ReactionInfo[] reactions = ParseReactions(root, speciesArray, speciesIndexMap, componentCount, solidDissolutionReactionIds);

                // 识别唯一的溶剂物种、质子与氢氧根, 并检查每个固相都有溶解反应.
                int solventSpeciesId = -1;
                int protonSpeciesId = -1;
                int hydroxideSpeciesId = -1;
                for (int index = 0; index < speciesArray.Length; index++)
                {
                    SpeciesInfo species = speciesArray[index];
                    if (species.Phase == SpeciesPhase.Solvent)
                    {
                        if (solventSpeciesId >= 0)
                        {
                            throw new InvalidDataException("化学目录只能包含一个溶剂物种.");
                        }

                        solventSpeciesId = index;
                    }
                    else if (species.Phase == SpeciesPhase.Solid)
                    {
                        if (solidDissolutionReactionIds[index] < 0)
                        {
                            throw new InvalidDataException("固相物种 " + species.Id + " 缺少唯一的溶解反应.");
                        }
                    }
                    else if (IsZeroComponent(species))
                    {
                        if (species.Charge == 1 && IsElementCounts(species, "H", 1))
                        {
                            protonSpeciesId = index;
                        }
                        else if (species.Charge == -1 && IsElementCounts(species, "H", 1, "O", 1))
                        {
                            hydroxideSpeciesId = index;
                        }
                    }
                }

                if (solventSpeciesId < 0)
                {
                    throw new InvalidDataException("化学目录缺少溶剂物种.");
                }

                ComponentInfo[] componentArray = new ComponentInfo[componentCount];
                for (int index = 0; index < componentCount; index++)
                {
                    componentArray[index] = new ComponentInfo(index, componentIds[index]);
                }

                // 构造化学目录并触发全活跃掩码的子系统编译校验.
                ChemicalCatalog catalog = new ChemicalCatalog
                (
                    speciesArray,
                    componentArray,
                    reactions,
                    solventSpeciesId,
                    solidDissolutionReactionIds,
                    protonSpeciesId,
                    hydroxideSpeciesId
                );

                ulong fullMask = componentCount == 64 ? ulong.MaxValue : ((1UL << componentCount) - 1UL);
                catalog.GetSubsystem(fullMask);
                return catalog;
            }
        }

        /// <summary>
        ///     解析元素符号与相对原子质量表.
        /// </summary>
        /// <param name="root">
        ///     化学数据 JSON 根节点.
        /// </param>
        /// <returns>
        ///     以元素符号为键的相对原子质量字典.
        /// </returns>
        private static Dictionary<string, double> ParseElements(JsonElement root)
        {
            JsonElement array = GetProperty(root, "elements", "根节点");
            if (array.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidDataException("elements 必须是数组.");
            }

            Dictionary<string, double> elements = new Dictionary<string, double>(StringComparer.Ordinal);
            int index = 0;
            foreach (JsonElement item in array.EnumerateArray())
            {
                string symbol = GetString(item, "symbol", "elements[" + index.ToString(CultureInfo.InvariantCulture) + "]");
                double atomicMass = GetDouble(item, "atomicMass", "元素 " + symbol);
                if (string.IsNullOrWhiteSpace(symbol))
                {
                    throw new InvalidDataException("元素符号不能为空.");
                }

                if (!double.IsFinite(atomicMass) || atomicMass <= 0)
                {
                    throw new InvalidDataException("元素 " + symbol + " 的相对原子质量无效.");
                }

                if (elements.ContainsKey(symbol))
                {
                    throw new InvalidDataException("元素符号重复: " + symbol);
                }

                elements[symbol] = atomicMass;
                index++;
            }

            if (elements.Count == 0)
            {
                throw new InvalidDataException("化学数据至少需要一个元素.");
            }

            return elements;
        }

        /// <summary>
        ///     解析组分标识列表并建立组分索引映射.
        /// </summary>
        /// <param name="root">
        ///     化学数据 JSON 根节点.
        /// </param>
        /// <param name="componentIndexMap">
        ///     输出组分标识到索引的映射.
        /// </param>
        /// <returns>
        ///     按声明顺序排列的组分标识列表.
        /// </returns>
        private static List<string> ParseComponents(JsonElement root, out Dictionary<string, int> componentIndexMap)
        {
            JsonElement array = GetProperty(root, "components", "根节点");
            if (array.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidDataException("components 必须是数组.");
            }

            List<string> components = new List<string>();
            componentIndexMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (JsonElement item in array.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String)
                {
                    throw new InvalidDataException("组分标识必须是字符串.");
                }

                string id = item.GetString() ?? string.Empty;
                if (id.Length == 0)
                {
                    throw new InvalidDataException("组分标识不能为空.");
                }

                if (componentIndexMap.ContainsKey(id))
                {
                    throw new InvalidDataException("组分标识重复: " + id);
                }

                componentIndexMap[id] = components.Count;
                components.Add(id);
            }

            if (components.Count > 64)
            {
                throw new InvalidDataException("组分数量超过 64, 无法用位掩码表示活跃子系统.");
            }

            return components;
        }

        /// <summary>
        ///     解析并校验物种列表, 包括相态、电荷、元素组成、组分计量与摩尔性质.
        /// </summary>
        /// <param name="root">
        ///     化学数据 JSON 根节点.
        /// </param>
        /// <param name="elements">
        ///     已解析的元素相对原子质量表.
        /// </param>
        /// <param name="componentIndexMap">
        ///     组分标识到索引的映射.
        /// </param>
        /// <param name="componentCount">
        ///     组分总数.
        /// </param>
        /// <returns>
        ///     按声明顺序排列的物种信息列表.
        /// </returns>
        private static List<SpeciesInfo> ParseSpecies
        (
            JsonElement root,
            Dictionary<string, double> elements,
            Dictionary<string, int> componentIndexMap,
            int componentCount
        )
        {
            JsonElement array = GetProperty(root, "species", "根节点");
            if (array.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidDataException("species 必须是数组.");
            }

            List<SpeciesInfo> result = new List<SpeciesInfo>();
            HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int index = 0;
            foreach (JsonElement item in array.EnumerateArray())
            {
                string context = "species[" + index.ToString(CultureInfo.InvariantCulture) + "]";
                string id = GetString(item, "id", context);
                if (id.Length == 0 || !ids.Add(id))
                {
                    throw new InvalidDataException("物种 id 为空或重复: " + id);
                }

                context = "物种 " + id;
                string formula = GetString(item, "formula", context);
                string name = GetString(item, "name", context);
                string phaseText = GetString(item, "phase", context);
                SpeciesPhase phase = ParsePhase(phaseText, id);
                int charge = GetInt(item, "charge", context);
                if ((phase == SpeciesPhase.Solvent || phase == SpeciesPhase.Solid) && charge != 0)
                {
                    throw new InvalidDataException("物种 " + id + " 为溶剂或固相, 电荷必须为 0.");
                }

                // 校验物种元素组成只引用已定义元素且计数为正整数.
                Dictionary<string, int> elementCounts = new Dictionary<string, int>(StringComparer.Ordinal);
                if (item.TryGetProperty("elements", out JsonElement elementsElement) && elementsElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (JsonProperty property in elementsElement.EnumerateObject())
                    {
                        if (!elements.ContainsKey(property.Name))
                        {
                            throw new InvalidDataException("物种 " + id + " 使用了未定义元素 " + property.Name + ".");
                        }

                        int count = ReadPositiveInt(property.Value, "物种 " + id + " 的元素 " + property.Name);
                        elementCounts[property.Name] = count;
                    }
                }

                if (elementCounts.Count == 0)
                {
                    throw new InvalidDataException("物种 " + id + " 缺少元素组成.");
                }

                // 按组分键填充组分计量向量, 未声明的组分系数保持为 0.
                double[] componentCounts = new double[componentCount];
                if (item.TryGetProperty("components", out JsonElement componentsElement) && componentsElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (JsonProperty property in componentsElement.EnumerateObject())
                    {
                        if (!componentIndexMap.TryGetValue(property.Name, out int componentIndex))
                        {
                            throw new InvalidDataException("物种 " + id + " 使用了未定义组分 " + property.Name + ".");
                        }

                        int count = ReadPositiveInt(property.Value, "物种 " + id + " 的组分 " + property.Name);
                        componentCounts[componentIndex] = count;
                    }
                }

                // 由元素组成推算摩尔质量, 并与数据字段在 0.01 g/mol 容差内核对.
                double molarMass = GetDouble(item, "molarMass", context);
                double computedMolarMass = 0;
                foreach (KeyValuePair<string, int> pair in elementCounts)
                {
                    computedMolarMass += elements[pair.Key] * pair.Value;
                }

                if (!double.IsFinite(molarMass) || Math.Abs(computedMolarMass - molarMass) > 0.01 + 1e-9)
                {
                    throw new InvalidDataException("物种 " + id + " 的摩尔质量字段与元素组成不一致: " + molarMass.ToString("G12", CultureInfo.InvariantCulture) + " vs " + computedMolarMass.ToString("G12", CultureInfo.InvariantCulture) + ".");
                }

                double apparentMolarVolume = 0;
                if (item.TryGetProperty("apparentMolarVolume", out JsonElement volumeElement))
                {
                    if (volumeElement.ValueKind != JsonValueKind.Number || !volumeElement.TryGetDouble(out apparentMolarVolume) || !double.IsFinite(apparentMolarVolume))
                    {
                        throw new InvalidDataException("物种 " + id + " 的表观摩尔体积无效.");
                    }
                }

                result.Add(new SpeciesInfo(index, id, formula, name, phase, charge, molarMass, apparentMolarVolume, componentCounts, elementCounts));
                index++;
            }

            if (result.Count == 0)
            {
                throw new InvalidDataException("化学目录至少需要一个物种.");
            }

            return result;
        }

        /// <summary>
        ///     解析并校验反应列表, 同时登记每个固相物种唯一的溶解反应.
        /// </summary>
        /// <param name="root">
        ///     化学数据 JSON 根节点.
        /// </param>
        /// <param name="speciesArray">
        ///     已解析的物种数组.
        /// </param>
        /// <param name="speciesIndexMap">
        ///     物种 id 到索引的映射.
        /// </param>
        /// <param name="componentCount">
        ///     组分总数.
        /// </param>
        /// <param name="solidDissolutionReactionIds">
        ///     固相物种索引到溶解反应索引的映射, 无对应反应时为 -1.
        /// </param>
        /// <returns>
        ///     按声明顺序排列的反应信息数组.
        /// </returns>
        private static ReactionInfo[] ParseReactions
        (
            JsonElement root,
            SpeciesInfo[] speciesArray,
            Dictionary<string, int> speciesIndexMap,
            int componentCount,
            int[] solidDissolutionReactionIds
        )
        {
            JsonElement array = GetProperty(root, "reactions", "根节点");
            if (array.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidDataException("reactions 必须是数组.");
            }

            List<ReactionInfo> reactions = new List<ReactionInfo>();
            HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int index = 0;
            foreach (JsonElement item in array.EnumerateArray())
            {
                string context = "reactions[" + index.ToString(CultureInfo.InvariantCulture) + "]";
                string id = GetString(item, "id", context);
                if (id.Length == 0 || !ids.Add(id))
                {
                    throw new InvalidDataException("反应 id 为空或重复: " + id);
                }

                context = "反应 " + id;
                double logK = GetDouble(item, "logK", context);
                if (!double.IsFinite(logK))
                {
                    throw new InvalidDataException("反应 " + id + " 的 logK 无效.");
                }

                List<int> reactantIds = new List<int>();
                List<int> reactantCounts = new List<int>();
                List<int> productIds = new List<int>();
                List<int> productCounts = new List<int>();
                ReadReactionSide(item, "reactants", id, speciesArray, speciesIndexMap, reactantIds, reactantCounts);
                ReadReactionSide(item, "products", id, speciesArray, speciesIndexMap, productIds, productCounts);
                if (reactantIds.Count == 0 || productIds.Count == 0)
                {
                    throw new InvalidDataException("反应 " + id + " 的反应物与产物不能为空.");
                }

                // 由反应物与产物计量构造净计量向量: 产物为正, 反应物为负.
                double[] net = new double[speciesArray.Length];
                for (int i = 0; i < reactantIds.Count; i++)
                {
                    net[reactantIds[i]] -= reactantCounts[i];
                }

                for (int i = 0; i < productIds.Count; i++)
                {
                    net[productIds[i]] += productCounts[i];
                }

                // 校验元素、组分与电荷守恒, 并检查固相溶解规则.
                ValidateReactionConservation(id, speciesArray, reactantIds, reactantCounts, productIds, productCounts, net, componentCount);
                int solidSpeciesId = ValidateSolidRule(id, speciesArray, reactantIds, reactantCounts, productIds, productCounts);
                if (solidSpeciesId >= 0)
                {
                    if (solidDissolutionReactionIds[solidSpeciesId] >= 0)
                    {
                        throw new InvalidDataException("固相物种 " + speciesArray[solidSpeciesId].Id + " 拥有多条溶解反应.");
                    }

                    solidDissolutionReactionIds[solidSpeciesId] = reactions.Count;
                }

                reactions.Add(new ReactionInfo(
                    id,
                    logK,
                    reactantIds.ToArray(),
                    reactantCounts.ToArray(),
                    productIds.ToArray(),
                    productCounts.ToArray(),
                    net,
                    solidSpeciesId));
                index++;
            }

            return reactions.ToArray();
        }

        /// <summary>
        ///     读取反应某一侧的物种与计量系数列表.
        /// </summary>
        /// <param name="reaction">
        ///     反应 JSON 对象.
        /// </param>
        /// <param name="sideName">
        ///     侧名称, 取值为 reactants 或 products.
        /// </param>
        /// <param name="reactionId">
        ///     反应 id, 用于错误信息.
        /// </param>
        /// <param name="speciesArray">
        ///     已解析的物种数组.
        /// </param>
        /// <param name="speciesIndexMap">
        ///     物种 id 到索引的映射.
        /// </param>
        /// <param name="speciesIds">
        ///     输出物种索引列表.
        /// </param>
        /// <param name="counts">
        ///     输出物种计量系数列表.
        /// </param>
        private static void ReadReactionSide
        (
            JsonElement reaction,
            string sideName,
            string reactionId,
            SpeciesInfo[] speciesArray,
            Dictionary<string, int> speciesIndexMap,
            List<int> speciesIds,
            List<int> counts
        )
        {
            JsonElement side = GetProperty(reaction, sideName, "反应 " + reactionId);
            if (side.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidDataException("反应 " + reactionId + " 的 " + sideName + " 必须是数组.");
            }

            foreach (JsonElement entry in side.EnumerateArray())
            {
                string speciesKey = GetString(entry, "species", "反应 " + reactionId);
                if (!speciesIndexMap.TryGetValue(speciesKey, out int speciesId))
                {
                    throw new InvalidDataException("反应 " + reactionId + " 引用了未知物种 " + speciesKey + ".");
                }

                int count = GetInt(entry, "count", "反应 " + reactionId);
                if (count <= 0)
                {
                    throw new InvalidDataException("反应 " + reactionId + " 的物种系数必须为正整数.");
                }

                speciesIds.Add(speciesId);
                counts.Add(count);
            }
        }

        /// <summary>
        ///     校验反应的元素守恒、组分守恒与电荷守恒.
        /// </summary>
        /// <param name="reactionId">
        ///     反应 id, 用于错误信息.
        /// </param>
        /// <param name="speciesArray">
        ///     已解析的物种数组.
        /// </param>
        /// <param name="reactantIds">
        ///     反应物物种索引列表.
        /// </param>
        /// <param name="reactantCounts">
        ///     反应物计量系数列表.
        /// </param>
        /// <param name="productIds">
        ///     产物物种索引列表.
        /// </param>
        /// <param name="productCounts">
        ///     产物计量系数列表.
        /// </param>
        /// <param name="net">
        ///     反应的净计量向量.
        /// </param>
        /// <param name="componentCount">
        ///     组分总数.
        /// </param>
        private static void ValidateReactionConservation
        (
            string reactionId,
            SpeciesInfo[] speciesArray,
            List<int> reactantIds,
            List<int> reactantCounts,
            List<int> productIds,
            List<int> productCounts,
            double[] net,
            int componentCount
        )
        {
            // 统计各元素净变化量并逐项要求归零.
            Dictionary<string, int> elementBalance = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < reactantIds.Count; i++)
            {
                SpeciesInfo species = speciesArray[reactantIds[i]];
                foreach (KeyValuePair<string, int> pair in species.Elements)
                {
                    elementBalance.TryGetValue(pair.Key, out int current);
                    elementBalance[pair.Key] = current - pair.Value * reactantCounts[i];
                }
            }

            for (int i = 0; i < productIds.Count; i++)
            {
                SpeciesInfo species = speciesArray[productIds[i]];
                foreach (KeyValuePair<string, int> pair in species.Elements)
                {
                    elementBalance.TryGetValue(pair.Key, out int current);
                    elementBalance[pair.Key] = current + pair.Value * productCounts[i];
                }
            }

            foreach (KeyValuePair<string, int> pair in elementBalance)
            {
                if (pair.Value != 0)
                {
                    throw new InvalidDataException("反应 " + reactionId + " 不满足元素守恒: 元素 " + pair.Key + " 净变化 " + pair.Value.ToString(CultureInfo.InvariantCulture) + ".");
                }
            }

            // 检查每个组分守恒及总电荷守恒.
            for (int component = 0; component < componentCount; component++)
            {
                double sum = 0;
                for (int i = 0; i < reactantIds.Count; i++)
                {
                    sum -= speciesArray[reactantIds[i]].ComponentCountsArray[component] * reactantCounts[i];
                }

                for (int i = 0; i < productIds.Count; i++)
                {
                    sum += speciesArray[productIds[i]].ComponentCountsArray[component] * productCounts[i];
                }

                if (Math.Abs(sum) > 1e-9)
                {
                    throw new InvalidDataException("反应 " + reactionId + " 不满足组分守恒: 组分索引 " + component.ToString(CultureInfo.InvariantCulture) + " 净变化 " + sum.ToString("G12", CultureInfo.InvariantCulture) + ".");
                }
            }

            double chargeChange = 0;
            for (int i = 0; i < reactantIds.Count; i++)
            {
                chargeChange -= speciesArray[reactantIds[i]].Charge * reactantCounts[i];
            }

            for (int i = 0; i < productIds.Count; i++)
            {
                chargeChange += speciesArray[productIds[i]].Charge * productCounts[i];
            }

            if (Math.Abs(chargeChange) > 1e-9)
            {
                throw new InvalidDataException("反应 " + reactionId + " 不满足电荷守恒.");
            }

            if (net.Length != speciesArray.Length)
            {
                throw new InvalidDataException("反应 " + reactionId + " 的净计量向量长度错误.");
            }
        }

        /// <summary>
        ///     校验反应的固相规则: 固相只能作为反应物出现且计量系数必须为 1.
        /// </summary>
        /// <param name="reactionId">
        ///     反应 id, 用于错误信息.
        /// </param>
        /// <param name="speciesArray">
        ///     已解析的物种数组.
        /// </param>
        /// <param name="reactantIds">
        ///     反应物物种索引列表.
        /// </param>
        /// <param name="reactantCounts">
        ///     反应物计量系数列表.
        /// </param>
        /// <param name="productIds">
        ///     产物物种索引列表.
        /// </param>
        /// <param name="productCounts">
        ///     产物计量系数列表.
        /// </param>
        /// <returns>
        ///     溶解反应对应的固相物种索引, 非固相溶解反应返回 -1.
        /// </returns>
        private static int ValidateSolidRule
        (
            string reactionId,
            SpeciesInfo[] speciesArray,
            List<int> reactantIds,
            List<int> reactantCounts,
            List<int> productIds,
            List<int> productCounts
        )
        {
            // 固相只能位于反应物侧, 且同一反应至多包含一个固相.
            int solidCount = 0;
            int solidSpeciesId = -1;
            bool solidOnReactantSide = false;
            int solidReactantCount = 0;
            for (int i = 0; i < reactantIds.Count; i++)
            {
                SpeciesInfo species = speciesArray[reactantIds[i]];
                if (species.Phase == SpeciesPhase.Solid)
                {
                    solidCount++;
                    solidSpeciesId = reactantIds[i];
                    solidOnReactantSide = true;
                    solidReactantCount = reactantCounts[i];
                }
                else if (species.Phase != SpeciesPhase.Aqueous && species.Phase != SpeciesPhase.Solvent)
                {
                    throw new InvalidDataException("反应 " + reactionId + " 含有非法相态物种 " + species.Id + ".");
                }
            }

            for (int i = 0; i < productIds.Count; i++)
            {
                SpeciesInfo species = speciesArray[productIds[i]];
                if (species.Phase == SpeciesPhase.Solid)
                {
                    throw new InvalidDataException("反应 " + reactionId + " 的产物侧不允许出现固相, 固相只能写在溶解反应反应物侧.");
                }

                if (species.Phase != SpeciesPhase.Aqueous && species.Phase != SpeciesPhase.Solvent)
                {
                    throw new InvalidDataException("反应 " + reactionId + " 含有非法相态物种 " + species.Id + ".");
                }
            }

            if (solidCount > 1)
            {
                throw new InvalidDataException("反应 " + reactionId + " 含有多个固相.");
            }

            if (solidCount == 1)
            {
                if (!solidOnReactantSide || solidReactantCount != 1)
                {
                    throw new InvalidDataException("固相溶解反应 " + reactionId + " 必须形如 1 份固相 -> 若干水溶液物种.");
                }

                return solidSpeciesId;
            }

            return -1;
        }

        /// <summary>
        ///     将相态文本解析为物种相态枚举.
        /// </summary>
        /// <param name="text">
        ///     相态文本, 支持 solvent / aqueous / solid.
        /// </param>
        /// <param name="speciesId">
        ///     物种 id, 用于错误信息.
        /// </param>
        /// <returns>
        ///     对应的物种相态.
        /// </returns>
        private static SpeciesPhase ParsePhase(string text, string speciesId)
        {
            if (string.Equals(text, "solvent", StringComparison.OrdinalIgnoreCase))
            {
                return SpeciesPhase.Solvent;
            }

            if (string.Equals(text, "aqueous", StringComparison.OrdinalIgnoreCase))
            {
                return SpeciesPhase.Aqueous;
            }

            if (string.Equals(text, "solid", StringComparison.OrdinalIgnoreCase))
            {
                return SpeciesPhase.Solid;
            }

            throw new InvalidDataException("物种 " + speciesId + " 的相态非法: " + text);
        }

        /// <summary>
        ///     判断物种是否不包含任何组分计量.
        /// </summary>
        /// <param name="species">
        ///     待检查的物种.
        /// </param>
        /// <returns>
        ///     所有组分计量系数均为 0 时返回 true.
        /// </returns>
        private static bool IsZeroComponent(SpeciesInfo species)
        {
            ReadOnlySpan<double> counts = species.ComponentCounts.Span;
            for (int index = 0; index < counts.Length; index++)
            {
                if (counts[index] != 0)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        ///     判断物种的元素组成是否恰好等于给定的元素符号与计数对.
        /// </summary>
        /// <param name="species">
        ///     待检查的物种.
        /// </param>
        /// <param name="pairs">
        ///     交替排列的元素符号与期望计数.
        /// </param>
        /// <returns>
        ///     元素种类与计数均完全匹配时返回 true.
        /// </returns>
        private static bool IsElementCounts(SpeciesInfo species, params object[] pairs)
        {
            if (species.Elements.Count * 2 != pairs.Length)
            {
                return false;
            }

            for (int index = 0; index < pairs.Length; index += 2)
            {
                string symbol = (string)pairs[index];
                int expected = (int)pairs[index + 1];
                if (!species.Elements.TryGetValue(symbol, out int actual) || actual != expected)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        ///     读取并校验正整数字段.
        /// </summary>
        /// <param name="value">
        ///     待读取的 JSON 值.
        /// </param>
        /// <param name="context">
        ///     错误信息中的字段上下文.
        /// </param>
        /// <returns>
        ///     解析得到的正整数.
        /// </returns>
        private static int ReadPositiveInt(JsonElement value, string context)
        {
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int count) || count <= 0)
            {
                throw new InvalidDataException(context + " 的计数必须为正整数.");
            }

            return count;
        }

        /// <summary>
        ///     读取必需的 JSON 属性.
        /// </summary>
        /// <param name="element">
        ///     所属 JSON 对象.
        /// </param>
        /// <param name="name">
        ///     属性名称.
        /// </param>
        /// <param name="context">
        ///     错误信息中的字段上下文.
        /// </param>
        /// <returns>
        ///     属性对应的 JSON 值.
        /// </returns>
        private static JsonElement GetProperty(JsonElement element, string name, string context)
        {
            if (!element.TryGetProperty(name, out JsonElement value))
            {
                throw new InvalidDataException(context + " 缺少字段 " + name + ".");
            }

            return value;
        }

        /// <summary>
        ///     读取必需的字符串属性.
        /// </summary>
        /// <param name="element">
        ///     所属 JSON 对象.
        /// </param>
        /// <param name="name">
        ///     属性名称.
        /// </param>
        /// <param name="context">
        ///     错误信息中的字段上下文.
        /// </param>
        /// <returns>
        ///     属性字符串值.
        /// </returns>
        private static string GetString(JsonElement element, string name, string context)
        {
            JsonElement value = GetProperty(element, name, context);
            if (value.ValueKind != JsonValueKind.String)
            {
                throw new InvalidDataException(context + " 的字段 " + name + " 必须是字符串.");
            }

            return value.GetString() ?? string.Empty;
        }

        /// <summary>
        ///     读取必需的整数属性.
        /// </summary>
        /// <param name="element">
        ///     所属 JSON 对象.
        /// </param>
        /// <param name="name">
        ///     属性名称.
        /// </param>
        /// <param name="context">
        ///     错误信息中的字段上下文.
        /// </param>
        /// <returns>
        ///     属性整数值.
        /// </returns>
        private static int GetInt(JsonElement element, string name, string context)
        {
            JsonElement value = GetProperty(element, name, context);
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int result))
            {
                throw new InvalidDataException(context + " 的字段 " + name + " 必须是整数.");
            }

            return result;
        }

        /// <summary>
        ///     读取必需的有限浮点属性.
        /// </summary>
        /// <param name="element">
        ///     所属 JSON 对象.
        /// </param>
        /// <param name="name">
        ///     属性名称.
        /// </param>
        /// <param name="context">
        ///     错误信息中的字段上下文.
        /// </param>
        /// <returns>
        ///     属性浮点数值.
        /// </returns>
        private static double GetDouble(JsonElement element, string name, string context)
        {
            JsonElement value = GetProperty(element, name, context);
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out double result) || !double.IsFinite(result))
            {
                throw new InvalidDataException(context + " 的字段 " + name + " 必须是有限数值.");
            }

            return result;
        }
    }
}
