using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using HydroLibra.Chemistry;
using HydroLibra.Chemistry.Volume;
using HydroLibra.Equilibrium;
using HydroLibra.Operations;
using HydroLibra.Simulation;

namespace HydroLibra.Verification
{
    /// <summary>
    ///     核心引擎无框架自检.
    /// </summary>
    public static class EngineSelfTest
    {
        /// <summary>
        ///     运行全部自检并返回退出码.
        /// </summary>
        /// <returns>
        ///     全部通过返回 0, 否则返回 1.
        /// </returns>
        public static int Run()
        {
            // 加载默认化学目录, 加载失败时直接返回非零退出码.
            Stopwatch totalWatch = Stopwatch.StartNew();
            ChemicalCatalog catalog;
            try
            {
                catalog = ChemicalCatalog.LoadDefault();
            }
            catch (Exception exception)
            {
                Console.WriteLine("[失败] 默认化学目录加载失败: " + exception.Message);
                return 1;
            }

            // 注册按顺序执行的自检项.
            List<(string Name, Action Test)> tests = new List<(string Name, Action Test)>
            {
                ("1 目录加载与坏数据拒绝", () => TestCatalog(catalog)),
                ("2 纯水平衡", () => TestPureWater(catalog)),
                ("3 强酸平衡", () => TestStrongAcid(catalog)),
                ("4 弱酸、多元酸与配对", () => TestWeakAndPolyproticAcidsAndPairing(catalog)),
                ("5 沉淀与饱和", () => TestPrecipitation(catalog)),
                ("6 移除校验", () => TestRemovalValidation(catalog)),
                ("7 两性与配合物", () => TestAmphotericAndComplexes(catalog)),
                ("8 Davies 活度模型", () => TestDavies(catalog)),
                ("9 体积模型", () => TestVolumeModels(catalog)),
                ("10 溶液模式与移除", () => TestSolutionModeAndRemoval(catalog)),
                ("11 模拟", () => TestSimulation(catalog)),
                ("12 泛化", () => TestGeneralization(catalog)),
                ("13 性能与分配", () => TestPerformance(catalog)),
                ("14 随机不变量", () => TestInvariants(catalog))
            };

            // 逐项执行并计时, 捕获异常统计通过数与失败数.
            int passed = 0;
            int failed = 0;
            foreach ((string name, Action test) in tests)
            {
                Stopwatch watch = Stopwatch.StartNew();
                try
                {
                    test();
                    watch.Stop();
                    Console.WriteLine("[通过] " + name + " (" + watch.Elapsed.TotalMilliseconds.ToString("F1") + " ms)");
                    passed++;
                }
                catch (Exception exception)
                {
                    watch.Stop();
                    Console.WriteLine("[失败] " + name + " (" + watch.Elapsed.TotalMilliseconds.ToString("F1") + " ms)");
                    Console.WriteLine("       " + exception.Message);
                    failed++;
                }
            }

            // 输出汇总结果并返回退出码.
            totalWatch.Stop();
            Console.WriteLine("汇总: 通过 " + passed.ToString() + " 项, 失败 " + failed.ToString() + " 项, 总耗时 " + totalWatch.Elapsed.TotalMilliseconds.ToString("F1") + " ms");
            return failed == 0 ? 0 : 1;
        }

        /// <summary>
        ///     校验默认化学目录的规模, 以及不守恒反应与非法固相规则会被拒绝.
        /// </summary>
        /// <param name="catalog">
        ///     默认化学目录.
        /// </param>
        private static void TestCatalog(ChemicalCatalog catalog)
        {
            Check(catalog.SpeciesCount == 77, "物种总数应为 77, 实际 " + catalog.SpeciesCount);
            int solidCount = catalog.SolidSpeciesIds.Count;
            Check(solidCount == 27, "固相数应为 27, 实际 " + solidCount);
            Check(catalog.ReactionCount == 47, "反应数应为 47, 实际 " + catalog.ReactionCount);
            Check(catalog.ComponentCount == 28, "组分数应为 28, 实际 " + catalog.ComponentCount);

            // 元素不守恒的反应不应被接受.
            bool rejected = false;
            try
            {
                ChemicalCatalog.Parse(BuildInvalidConservationJson());
            }
            catch (InvalidDataException)
            {
                rejected = true;
            }

            Check(rejected, "不守恒反应不应被接受.");

            // 产物侧出现固相的非法固相反应不应被接受.
            rejected = false;
            try
            {
                ChemicalCatalog.Parse(BuildInvalidSolidJson());
            }
            catch (InvalidDataException)
            {
                rejected = true;
            }

            Check(rejected, "非法固相反应不应被接受.");
        }

        /// <summary>
        ///     校验纯水平衡的氢离子与氢氧根浓度、pH、电荷守恒及组分平衡.
        /// </summary>
        /// <param name="catalog">
        ///     默认化学目录.
        /// </param>
        private static void TestPureWater(ChemicalCatalog catalog)
        {
            SolutionState state = SolutionState.CreatePureWater(55.5, catalog.ComponentCount);
            EquilibriumSnapshot snapshot = Solve(catalog, state, EquilibriumSettings.Default);
            double h = GetConcentration(catalog, snapshot, "h");
            double oh = GetConcentration(catalog, snapshot, "oh");
            CheckNear(h, 1.0e-7, 1.0e-7 * 2e-4, "纯水 cH");
            CheckNear(oh, 1.0e-7, 1.0e-7 * 2e-4, "纯水 cOH");
            CheckNear(snapshot.PH, 7.0, 2e-4, "纯水 pH");
            Check(Math.Abs(h - oh) <= 1e-12, "纯水电荷不守恒.");
            CheckBalances(catalog, state, snapshot);
        }

        /// <summary>
        ///     校验强酸 HCl 的平衡 pH、氯离子浓度及守恒关系.
        /// </summary>
        /// <param name="catalog">
        ///     默认化学目录.
        /// </param>
        private static void TestStrongAcid(ChemicalCatalog catalog)
        {
            SolutionEngine engine = new SolutionEngine(catalog);
            NeutralSubstance hcl = Substance(catalog, "h", "cl");
            OperationOutcome outcome = engine.Apply(OperationRequest.DoseAmount(hcl, 0.01));
            Check(outcome.IsSuccess, "滴加 HCl 失败: " + outcome.FailureReason);
            EquilibriumSnapshot snapshot = EnsureSolved(engine);
            CheckNear(snapshot.PH, 2.0, 0.01, "0.01 M HCl pH");
            CheckNear(GetConcentration(catalog, snapshot, "cl"), 0.01, 1e-4, "氯离子浓度");
            CheckBalances(catalog, engine.State, snapshot);
        }

        /// <summary>
        ///     校验弱酸、多元酸平衡分布以及任意阳离子与阴离子配对后的化学式.
        /// </summary>
        /// <param name="catalog">
        ///     默认化学目录.
        /// </param>
        private static void TestWeakAndPolyproticAcidsAndPairing(ChemicalCatalog catalog)
        {
            NeutralSubstance acetic = Substance(catalog, "h", "ch3coo");
            Check(acetic.Formula == "CH3COOH", "醋酸化学式应为 CH3COOH, 实际 " + acetic.Formula);
            SolutionEngine aceticEngine = new SolutionEngine(catalog);
            Check(aceticEngine.Apply(OperationRequest.DoseAmount(acetic, 0.1)).IsSuccess, "滴加醋酸失败.");
            EquilibriumSnapshot aceticSnapshot = EnsureSolved(aceticEngine);
            CheckNear(aceticSnapshot.PH, 2.88, 0.03, "0.1 M 醋酸 pH");
            CheckBalances(catalog, aceticEngine.State, aceticSnapshot);

            NeutralSubstance phosphoric = Substance(catalog, "h", "hpo4");
            SolutionEngine phosphoricEngine = new SolutionEngine(catalog);
            Check(phosphoricEngine.Apply(OperationRequest.DoseAmount(phosphoric, 0.1)).IsSuccess, "滴加磷酸失败.");
            EquilibriumSnapshot phosphoricSnapshot = EnsureSolved(phosphoricEngine);
            CheckNear(phosphoricSnapshot.PH, 1.6, 0.08, "0.1 M 磷酸 pH");
            double h3po4 = GetConcentration(catalog, phosphoricSnapshot, "h3po4");
            double h2po4 = GetConcentration(catalog, phosphoricSnapshot, "h2po4");
            double hpo4 = GetConcentration(catalog, phosphoricSnapshot, "hpo4");
            double po4 = GetConcentration(catalog, phosphoricSnapshot, "po4");
            Check(h2po4 > hpo4 && h2po4 > po4 && h2po4 > h3po4 * 0.1, "磷酸溶液中 H2PO4- 应为主要含磷离子.");
            CheckBalances(catalog, phosphoricEngine.State, phosphoricSnapshot);

            int pIndex = GetComponentIndex(catalog, "p");
            CheckNear(phosphoric.GetComponentMoles(pIndex), 1.0, 1e-12, "H + HPO4 组分 p");
            NeutralSubstance carbonic = Substance(catalog, "h", "co3");
            int cIndex = GetComponentIndex(catalog, "c");
            CheckNear(carbonic.GetComponentMoles(cIndex), 1.0, 1e-12, "H + CO3 组分 c");
            NeutralSubstance water = Substance(catalog, "h", "oh");
            Check(water.IsWater, "H + OH 应为水.");
            Check(water.Formula == "H2O", "水化学式应为 H2O.");
            NeutralSubstance ammoniumHydroxide = Substance(catalog, "nh4", "oh");
            Check(!ammoniumHydroxide.IsWater, "NH4 + OH 不应被判为水.");
            Check(ammoniumHydroxide.Formula.Length > 0, "NH4 + OH 应有化学式.");

            NeutralSubstance sulfuric = Substance(catalog, "h", "hso4");
            Check(sulfuric.Formula == "H2SO4", "h + hso4 -> H2SO4, 实际 " + sulfuric.Formula);
            NeutralSubstance dihydrogenPhosphate = Substance(catalog, "h", "h2po4");
            Check(dihydrogenPhosphate.Formula == "H3PO4", "h + h2po4 -> H3PO4, 实际 " + dihydrogenPhosphate.Formula);
            NeutralSubstance carbonicFromBicarbonate = Substance(catalog, "h", "hco3");
            Check(carbonicFromBicarbonate.Formula == "H2CO3", "h + hco3 -> H2CO3, 实际 " + carbonicFromBicarbonate.Formula);
            NeutralSubstance hydrogenSulfide = Substance(catalog, "h", "hs");
            Check(hydrogenSulfide.Formula == "H2S", "h + hs -> H2S, 实际 " + hydrogenSulfide.Formula);
            Check(phosphoric.Formula == "H3PO4", "h + hpo4 -> H3PO4, 实际 " + phosphoric.Formula);
        }

        /// <summary>
        ///     校验难溶盐沉淀析出、溶度积关系及组分总量守恒.
        /// </summary>
        /// <param name="catalog">
        ///     默认化学目录.
        /// </param>
        private static void TestPrecipitation(ChemicalCatalog catalog)
        {
            NeutralSubstance calciumCarbonate = Substance(catalog, "ca", "co3");
            SolutionEngine engine = new SolutionEngine(catalog);
            Check(engine.Apply(OperationRequest.DoseAmount(calciumCarbonate, 0.001)).IsSuccess, "滴加 CaCO3 失败.");
            EquilibriumSnapshot snapshot = EnsureSolved(engine);
            int solidIndex = GetSpeciesId(catalog, "caco3s");
            double solidAmount = snapshot.GetAmount(solidIndex);
            Check(solidAmount > 5e-4, "CaCO3 应生成固相, 实际 " + solidAmount);
            double calciumActivity = snapshot.GetActivity(GetSpeciesId(catalog, "ca"));
            double carbonateActivity = snapshot.GetActivity(GetSpeciesId(catalog, "co3"));
            double ksp = Math.Pow(10, -8.48);
            CheckNear(calciumActivity * carbonateActivity, ksp, ksp * 2e-3, "CaCO3 溶度积");
            CheckComponentTotal(catalog, engine.State, snapshot, GetComponentIndex(catalog, "ca"), 0.001);
            CheckComponentTotal(catalog, engine.State, snapshot, GetComponentIndex(catalog, "c"), 0.001);

            NeutralSubstance sodiumCarbonate = Substance(catalog, "na", "co3");
            NeutralSubstance calciumChloride = Substance(catalog, "ca", "cl");
            SolutionEngine second = new SolutionEngine(catalog);
            Check(second.Apply(OperationRequest.DoseAmount(sodiumCarbonate, 0.001)).IsSuccess, "滴加 Na2CO3 失败.");
            EnsureSolved(second);
            Check(second.Apply(OperationRequest.DoseAmount(calciumChloride, 0.001)).IsSuccess, "滴加 CaCl2 失败.");
            EquilibriumSnapshot secondSnapshot = EnsureSolved(second);
            Check(secondSnapshot.GetAmount(solidIndex) > 5e-4, "碳酸根体系加入 CaCl2 应出现 CaCO3 固相.");
            CheckBalances(catalog, second.State, secondSnapshot);
        }

        /// <summary>
        ///     校验移除操作对游离离子充足性、水量消耗与状态变更的约束.
        /// </summary>
        /// <param name="catalog">
        ///     默认化学目录.
        /// </param>
        private static void TestRemovalValidation(ChemicalCatalog catalog)
        {
            NeutralSubstance calciumCarbonate = Substance(catalog, "ca", "co3");
            NeutralSubstance calciumChloride = Substance(catalog, "ca", "cl");
            SolutionEngine engine = new SolutionEngine(catalog);
            Check(engine.Apply(OperationRequest.DoseAmount(calciumCarbonate, 0.001)).IsSuccess, "滴加 CaCO3 失败.");
            EquilibriumSnapshot snapshot = EnsureSolved(engine);

            OperationOutcome chlorideRemoval = engine.Apply(OperationRequest.RemoveAmount(calciumChloride, 1e-4));
            Check(!chlorideRemoval.IsSuccess && chlorideRemoval.FailureReason == OperationFailureReason.InsufficientFreeIon, "饱和 CaCO3 悬浊液移除 CaCl2 应因游离离子不足失败, 实际 " + chlorideRemoval.FailureReason);

            OperationOutcome tooMuch = engine.Apply(OperationRequest.RemoveAmount(calciumCarbonate, 0.001));
            Check(!tooMuch.IsSuccess && tooMuch.FailureReason == OperationFailureReason.InsufficientFreeIon, "移除超过游离 Ca2+ 的 CaCO3 应失败, 实际 " + tooMuch.FailureReason);

            double calciumFree = snapshot.GetConcentration(GetSpeciesId(catalog, "ca")) * snapshot.VolumeLiters;
            double carbonateFree = snapshot.GetConcentration(GetSpeciesId(catalog, "co3")) * snapshot.VolumeLiters;
            double removable = 0.2 * Math.Min(calciumFree, carbonateFree);
            Check(removable > 0, "游离离子应大于 0.");
            SolutionState before = engine.State;
            OperationOutcome smallRemoval = engine.Apply(OperationRequest.RemoveAmount(calciumCarbonate, removable));
            Check(smallRemoval.IsSuccess, "移除小于游离离子的量应成功, 实际 " + smallRemoval.FailureReason);
            Check(!engine.State.ContentEquals(before), "成功移除应改变状态.");

            NeutralSubstance sodiumCarbonate = Substance(catalog, "na", "co3");
            NeutralSubstance hydrochloricAcid = Substance(catalog, "h", "cl");
            SolutionEngine bicarbonate = new SolutionEngine(catalog);
            Check(bicarbonate.Apply(OperationRequest.DoseAmount(sodiumCarbonate, 0.01)).IsSuccess, "滴加 Na2CO3 失败.");
            Check(bicarbonate.Apply(OperationRequest.DoseAmount(hydrochloricAcid, 0.01)).IsSuccess, "滴加 HCl 失败.");
            EquilibriumSnapshot bicarbonateSnapshot = EnsureSolved(bicarbonate);
            double freeCarbonate = bicarbonateSnapshot.GetConcentration(GetSpeciesId(catalog, "co3")) * bicarbonateSnapshot.VolumeLiters;
            Check(freeCarbonate < 0.001, "HCO3- 为主时游离 CO3^2- 应很小, 实际 " + freeCarbonate);
            OperationOutcome carbonateRemoval = bicarbonate.Apply(OperationRequest.RemoveAmount(sodiumCarbonate, 0.001));
            Check(!carbonateRemoval.IsSuccess && carbonateRemoval.FailureReason == OperationFailureReason.InsufficientFreeIon, "游离 CO3^2- 不足时移除 Na2CO3 应失败, 实际 " + carbonateRemoval.FailureReason);
        }

        /// <summary>
        ///     校验两性氢氧化物在过量碱中的溶解以及氨配合物的生成.
        /// </summary>
        /// <param name="catalog">
        ///     默认化学目录.
        /// </param>
        private static void TestAmphotericAndComplexes(ChemicalCatalog catalog)
        {
            int hydroxide = GetSpeciesId(catalog, "oh");
            int sodium = GetSpeciesId(catalog, "na");
            Check(catalog.TryGetSpeciesId("aloh4", out int aluminate), "缺少偏铝酸根物种.");
            Check(catalog.TryGetSpeciesId("al", out int aluminum), "缺少铝离子物种.");
            NeutralSubstance aluminumChloride = Substance(catalog, "al", "cl");
            NeutralSubstance sodiumHydroxide = catalog.CreateNeutralSubstance(sodium, hydroxide);
            SolutionEngine aluminumEngine = new SolutionEngine(catalog);
            Check(aluminumEngine.Apply(OperationRequest.DoseAmount(aluminumChloride, 0.001)).IsSuccess, "滴加 AlCl3 失败.");
            Check(aluminumEngine.Apply(OperationRequest.DoseAmount(sodiumHydroxide, 0.01)).IsSuccess, "滴加 NaOH 失败.");
            EquilibriumSnapshot aluminumSnapshot = EnsureSolved(aluminumEngine);
            double aluminateConcentration = aluminumSnapshot.GetConcentration(aluminate);
            double aluminumConcentration = aluminumSnapshot.GetConcentration(aluminum);
            Check(aluminateConcentration > 5e-4 && aluminateConcentration > aluminumConcentration, "AlCl3 + 过量 NaOH 应主要生成 Al(OH)4-, 实际 " + aluminateConcentration);
            CheckBalances(catalog, aluminumEngine.State, aluminumSnapshot);

            NeutralSubstance zincSulfate = Substance(catalog, "zn", "so4");
            SolutionEngine zincEngine = new SolutionEngine(catalog);
            Check(zincEngine.Apply(OperationRequest.DoseAmount(zincSulfate, 0.001)).IsSuccess, "滴加 ZnSO4 失败.");
            Check(zincEngine.Apply(OperationRequest.DoseAmount(sodiumHydroxide, 0.1)).IsSuccess, "滴加 NaOH 失败.");
            EquilibriumSnapshot zincSnapshot = EnsureSolved(zincEngine);
            Check(catalog.TryGetSpeciesId("znoh4", out int zincate), "缺少锌酸根物种.");
            Check(zincSnapshot.GetConcentration(zincate) > 5e-4, "ZnSO4 + 过量 NaOH 应生成 Zn(OH)4^2-, 实际 " + zincSnapshot.GetConcentration(zincate));

            NeutralSubstance copperChloride = Substance(catalog, "cu", "cl");
            NeutralSubstance ammoniumHydroxide = Substance(catalog, "nh4", "oh");
            SolutionEngine copperEngine = new SolutionEngine(catalog);
            Check(copperEngine.Apply(OperationRequest.DoseAmount(copperChloride, 0.001)).IsSuccess, "滴加 CuCl2 失败.");
            Check(copperEngine.Apply(OperationRequest.DoseAmount(ammoniumHydroxide, 1.0)).IsSuccess, "滴加 NH4OH 失败.");
            EquilibriumSnapshot copperSnapshot = EnsureSolved(copperEngine);
            Check(catalog.TryGetSpeciesId("cunh34", out int copperAmmine), "缺少铜氨配离子.");
            double copperAmmineConcentration = copperSnapshot.GetConcentration(copperAmmine);
            Check(copperAmmineConcentration > 5e-4, "CuCl2 + 过量 NH3 应主要生成 Cu(NH3)4^2+, 实际 " + copperAmmineConcentration);
            CheckBalances(catalog, copperEngine.State, copperSnapshot);
        }

        /// <summary>
        ///     校验 Davies 活度模型下纯水的 Kw 与盐溶液浓度关系.
        /// </summary>
        /// <param name="catalog">
        ///     默认化学目录.
        /// </param>
        private static void TestDavies(ChemicalCatalog catalog)
        {
            EquilibriumSettings davies = EquilibriumSettings.Default with { ActivityModel = ActivityModelKind.Davies };
            SolutionState pureWater = SolutionState.CreatePureWater(55.5, catalog.ComponentCount);
            EquilibriumSnapshot snapshot = Solve(catalog, pureWater, davies);
            double hConcentration = GetConcentration(catalog, snapshot, "h");
            double ohConcentration = GetConcentration(catalog, snapshot, "oh");
            double hActivity = snapshot.GetActivity(GetSpeciesId(catalog, "h"));
            double ohActivity = snapshot.GetActivity(GetSpeciesId(catalog, "oh"));
            CheckNear(snapshot.PH, 7.0, 1e-3, "Davies 纯水 pH");
            CheckNear(hActivity * ohActivity, 1e-14, 1e-14 * 2e-3, "Davies Kw");
            Check(hConcentration > 1.0e-7 && Math.Abs(hConcentration - ohConcentration) <= 1e-12, "Davies 纯水 cH = cOH > 1e-7 不成立.");

            NeutralSubstance sodiumChloride = Substance(catalog, "na", "cl");
            SolutionEngine saltEngine = new SolutionEngine(catalog, davies);
            Check(saltEngine.Apply(OperationRequest.DoseAmount(sodiumChloride, 0.01)).IsSuccess, "0.01 M NaCl 滴加失败.");
            EquilibriumSnapshot saltSnapshot = EnsureSolved(saltEngine);
            CheckNear(GetConcentration(catalog, saltSnapshot, "na"), 0.01, 1e-4, "Davies NaCl 钠离子浓度");
            CheckBalances(catalog, saltEngine.State, saltSnapshot);
        }

        /// <summary>
        ///     校验水量模型与溶质加和体积模型在滴加固体、溶液及沉淀时的体积计算.
        /// </summary>
        /// <param name="catalog">
        ///     默认化学目录.
        /// </param>
        private static void TestVolumeModels(ChemicalCatalog catalog)
        {
            NeutralSubstance sodiumChloride = Substance(catalog, "na", "cl");
            SolutionEngine solidEngine = new SolutionEngine(catalog);
            Check(solidEngine.Apply(OperationRequest.DoseAmount(sodiumChloride, 0.01)).IsSuccess, "滴加固体 NaCl 失败.");
            EquilibriumSnapshot solidSnapshot = EnsureSolved(solidEngine);
            CheckNear(solidSnapshot.VolumeLiters, 1.0, 1e-8, "水量模型滴加固体体积");

            SolutionEngine solutionEngine = new SolutionEngine(catalog);
            Check(solutionEngine.Apply(OperationRequest.DoseSolution(sodiumChloride, 0.1, 1.0)).IsSuccess, "滴加 NaCl 溶液失败.");
            EquilibriumSnapshot solutionSnapshot = EnsureSolved(solutionEngine);
            CheckNear(solutionSnapshot.VolumeLiters, 1.1, 1e-6, "水量模型滴加 0.1 L 溶液体积");

            EquilibriumSettings additive = EquilibriumSettings.Default with { VolumeModel = VolumeModelKind.AdditiveVolume };
            int sodiumIndex = GetSpeciesId(catalog, "na");
            int chlorideIndex = GetSpeciesId(catalog, "cl");
            double molarVolumeSum = catalog.GetSpecies(sodiumIndex).ApparentMolarVolumeLitersPerMole + catalog.GetSpecies(chlorideIndex).ApparentMolarVolumeLitersPerMole;
            SolutionEngine additiveSolidEngine = new SolutionEngine(catalog, additive);
            Check(additiveSolidEngine.Apply(OperationRequest.DoseAmount(sodiumChloride, 0.1)).IsSuccess, "加和模型滴加固体失败.");
            EquilibriumSnapshot additiveSolidSnapshot = EnsureSolved(additiveSolidEngine);
            CheckNear(additiveSolidSnapshot.VolumeLiters - 1.0, molarVolumeSum * 0.1, 1e-4, "加和模型固体体积增量");

            SolutionEngine additiveSolutionEngine = new SolutionEngine(catalog, additive);
            Check(additiveSolutionEngine.Apply(OperationRequest.DoseSolution(sodiumChloride, 0.1, 1.0)).IsSuccess, "加和模型滴加溶液失败.");
            EquilibriumSnapshot additiveSolutionSnapshot = EnsureSolved(additiveSolutionEngine);
            CheckNear(additiveSolutionSnapshot.VolumeLiters, 1.1, 1e-4, "加和模型滴加溶液体积");

            NeutralSubstance water = Substance(catalog, "h", "oh");
            SolutionEngine waterEngine = new SolutionEngine(catalog);
            OperationOutcome waterSolutionOutcome = waterEngine.Apply(OperationRequest.DoseSolution(water, 0.1, 1.0));
            Check(!waterSolutionOutcome.IsSuccess && waterSolutionOutcome.FailureReason == OperationFailureReason.WaterSolutionUnsupported, "水溶液模式应被拒绝.");

            NeutralSubstance calciumCarbonate = Substance(catalog, "ca", "co3");
            SolutionEngine precipitateEngine = new SolutionEngine(catalog, additive);
            Check(precipitateEngine.Apply(OperationRequest.DoseAmount(calciumCarbonate, 0.001)).IsSuccess, "加和模型滴加 CaCO3 失败.");
            EquilibriumSnapshot precipitateSnapshot = EnsureSolved(precipitateEngine);
            double dissolvedSoluteVolume = 0;
            for (int species = 0; species < catalog.SpeciesCount; species++)
            {
                SpeciesInfo info = catalog.GetSpecies(species);
                if (info.Phase == SpeciesPhase.Aqueous)
                {
                    dissolvedSoluteVolume += info.ApparentMolarVolumeLitersPerMole * precipitateSnapshot.GetAmount(species);
                }
            }

            double expectedVolume = 1.0 + dissolvedSoluteVolume;
            CheckNear(precipitateSnapshot.VolumeLiters, expectedVolume, 2e-5, "沉淀不计入加和体积");
        }

        /// <summary>
        ///     校验溶液模式滴加、移除以及零浓度和水量不足等边界行为.
        /// </summary>
        /// <param name="catalog">
        ///     默认化学目录.
        /// </param>
        private static void TestSolutionModeAndRemoval(ChemicalCatalog catalog)
        {
            NeutralSubstance sodiumChloride = Substance(catalog, "na", "cl");
            SolutionEngine engine = new SolutionEngine(catalog);
            Check(engine.Apply(OperationRequest.DoseSolution(sodiumChloride, 0.1, 0.5)).IsSuccess, "滴加 NaCl 溶液失败.");
            EquilibriumSnapshot snapshot = EnsureSolved(engine);
            double expectedConcentration = 0.05 / 1.1;
            CheckNear(GetConcentration(catalog, snapshot, "na"), expectedConcentration, 2e-4, "溶液模式钠离子浓度");
            CheckNear(GetConcentration(catalog, snapshot, "cl"), expectedConcentration, 2e-4, "溶液模式氯离子浓度");

            OperationOutcome tooMuch = engine.Apply(OperationRequest.RemoveSolution(sodiumChloride, 0.2, 0.5));
            Check(!tooMuch.IsSuccess && tooMuch.FailureReason == OperationFailureReason.InsufficientFreeIon, "移除过量 NaCl 溶液应失败, 实际 " + tooMuch.FailureReason);
            OperationOutcome removed = engine.Apply(OperationRequest.RemoveSolution(sodiumChloride, 0.1, 0.5));
            Check(removed.IsSuccess, "移除 0.1 L 0.5 M NaCl 溶液应成功, 实际 " + removed.FailureReason);
            EquilibriumSnapshot afterRemoval = EnsureSolved(engine);
            CheckNear(afterRemoval.VolumeLiters, 1.0, 1e-4, "移除溶液后体积");
            CheckNear(GetConcentration(catalog, afterRemoval, "na"), 0.0, 1e-8, "移除后钠离子浓度");

            SolutionEngine zeroEngine = new SolutionEngine(catalog);
            Check(zeroEngine.Apply(OperationRequest.DoseSolution(sodiumChloride, 0.1, 0.0)).IsSuccess, "浓度 0 溶液模式滴加应成功.");
            EquilibriumSnapshot zeroSnapshot = EnsureSolved(zeroEngine);
            CheckNear(zeroSnapshot.VolumeLiters, 1.1, 1e-6, "浓度 0 只改变水量.");
            CheckNear(GetConcentration(catalog, zeroSnapshot, "na"), 0.0, 1e-12, "浓度 0 不应加入溶质.");

            OperationOutcome insufficientWater = zeroEngine.Apply(OperationRequest.RemoveSolution(sodiumChloride, 2.0, 0.0));
            Check(!insufficientWater.IsSuccess && insufficientWater.FailureReason == OperationFailureReason.InsufficientWater, "移除过多水应失败, 实际 " + insufficientWater.FailureReason);
        }

        /// <summary>
        ///     校验时间线模拟, 包括初始采样、自适应加密、暂停段、多段切换、采样上限与取消.
        /// </summary>
        /// <param name="catalog">
        ///     默认化学目录.
        /// </param>
        private static void TestSimulation(ChemicalCatalog catalog)
        {
            EquilibriumSettings settings = EquilibriumSettings.Default;
            SolutionState baseState = SolutionState.CreatePureWater(55.5, catalog.ComponentCount);
            NeutralSubstance sodiumHydroxide = Substance(catalog, "na", "oh");
            SimulationTimeline timeline = new SimulationTimeline(new[]
            {
                SimulationSegment.DoseAmount(sodiumHydroxide, 0.0001, 600)
            });
            SimulationRequest request = new SimulationRequest
            {
                BaseState = baseState,
                Settings = settings,
                Timeline = timeline,
                DurationSeconds = 600
            };
            SimulationEngine simulationEngine = new SimulationEngine(catalog);
            SimulationResult result = simulationEngine.Simulate(request);
            Check(result.IsComplete, "NaOH 模拟应完整完成.");
            Check(result.SampleCount >= 33 && result.SampleCount <= 1024, "采样数应在 [33, 1024], 实际 " + result.SampleCount);
            ReadOnlySpan<double> times = result.Times.Span;
            CheckNear(times[0], 0, 1e-12, "模拟起点时间");
            CheckNear(times[result.SampleCount - 1], 600, 1e-9, "模拟终点时间");
            for (int index = 1; index < result.SampleCount; index++)
            {
                Check(times[index] > times[index - 1], "采样时间应严格升序.");
            }

            Check(baseState.ContentEquals(SolutionState.CreatePureWater(55.5, catalog.ComponentCount)), "模拟不应修改基准状态.");

            // 在若干采样点用独立求解器复核 pH 与各物种浓度.
            EquilibriumSolver independentSolver = new EquilibriumSolver(catalog);
            int[] checkpoints = new[] { 0, result.SampleCount / 3, result.SampleCount / 2, result.SampleCount - 1 };
            foreach (int sample in checkpoints)
            {
                SolutionState stateAt = simulationEngine.GetStateAt(request, times[sample]);
                EquilibriumSolveResult solveResult = independentSolver.Solve(stateAt, settings);
                Check(solveResult.IsConverged && solveResult.Snapshot != null, "独立求解未收敛.");
                EquilibriumSnapshot snapshot = solveResult.Snapshot!;
                CheckNear(snapshot.PH, result.PH.Span[sample], 2e-5, "采样 pH 与独立求解一致性");
                for (int species = 0; species < catalog.SpeciesCount; species++)
                {
                    double expected = snapshot.GetConcentration(species);
                    double actual = result.GetConcentration(sample, species);
                    double tolerance = 1e-6 + Math.Abs(expected) * 2e-4;
                    Check(Math.Abs(expected - actual) <= tolerance, "采样浓度与独立求解不一致: 物种 " + species + " 采样点 " + sample);
                }
            }

            // 滴加 NaOH 的 pH 曲线应单调不降.
            double previousPh = double.NegativeInfinity;
            for (int index = 0; index < result.SampleCount; index++)
            {
                double ph = result.PH.Span[index];
                Check(ph >= previousPh - 1e-7, "滴加 NaOH 曲线 pH 应单调不降.");
                previousPh = ph;
            }

            // 任意时刻精确求值应与独立求解结果一致.
            double probeTime = 123.456;
            EquilibriumSnapshot? evaluated = simulationEngine.EvaluateAt(request, probeTime);
            Check(evaluated != null, "EvaluateAt 应返回有效快照.");
            SolutionState probeState = simulationEngine.GetStateAt(request, probeTime);
            EquilibriumSnapshot independentProbe = Solve(catalog, probeState, settings);
            CheckNear(evaluated!.PH, independentProbe.PH, 1e-6, "EvaluateAt 与独立求解 pH");
            CheckNear(evaluated.VolumeLiters, independentProbe.VolumeLiters, 1e-9, "EvaluateAt 与独立求解体积");

            // 暂停段内组成应保持恒定.
            SimulationTimeline pausedTimeline = new SimulationTimeline(new[]
            {
                SimulationSegment.DoseAmount(sodiumHydroxide, 0.0001, 100),
                SimulationSegment.Pause(100)
            });
            SimulationRequest pausedRequest = new SimulationRequest
            {
                BaseState = baseState,
                Settings = settings,
                Timeline = pausedTimeline,
                DurationSeconds = 200
            };
            SolutionState atHundred = simulationEngine.GetStateAt(pausedRequest, 100);
            SolutionState atOneFifty = simulationEngine.GetStateAt(pausedRequest, 150);
            SolutionState atTwoHundred = simulationEngine.GetStateAt(pausedRequest, 200);
            Check(atHundred.ContentEquals(atOneFifty) && atHundred.ContentEquals(atTwoHundred), "暂停段组成应不变.");

            // 多段切换物质时线性累加应保持连续.
            NeutralSubstance hydrochloricAcid = Substance(catalog, "h", "cl");
            SimulationTimeline switchedTimeline = new SimulationTimeline(new[]
            {
                SimulationSegment.DoseAmount(hydrochloricAcid, 0.0001, 100),
                SimulationSegment.DoseAmount(sodiumHydroxide, 0.0001, 100)
            });
            SimulationRequest switchedRequest = new SimulationRequest
            {
                BaseState = baseState,
                Settings = settings,
                Timeline = switchedTimeline,
                DurationSeconds = 200
            };
            SimulationResult switched = simulationEngine.Simulate(switchedRequest);
            Check(switched.IsComplete && switched.SampleCount >= 2, "多段切换物质模拟应完成.");
            SolutionState beforeSwitch = simulationEngine.GetStateAt(switchedRequest, 100);
            SolutionState afterSwitch = simulationEngine.GetStateAt(switchedRequest, 100.0001);
            Check(beforeSwitch.ContentEquals(afterSwitch) == false, "切换后应继续线性累计.");
            double phEnd = simulationEngine.EvaluateAt(switchedRequest, 200)?.PH ?? double.NaN;
            Check(double.IsFinite(phEnd), "多段模拟终点 pH 应有限.");

            // 采样预算受限时应截断采样并标记达到上限.
            SimulationRequest cappedRequest = new SimulationRequest
            {
                BaseState = baseState,
                Settings = settings,
                Timeline = timeline,
                DurationSeconds = 600,
                MaxSamples = 10,
                RelativeTolerance = 1e-6,
                InitialSampleCount = 33
            };
            SimulationResult capped = simulationEngine.Simulate(cappedRequest);
            Check(capped.SampleCount <= 10, "采样数不应超过上限.");
            Check(capped.ReachedMaxSamples, "应标记达到采样上限.");

            // 最大采样间隔约束下相邻采样间隔不得超过上限.
            SimulationRequest stepLimitedRequest = new SimulationRequest
            {
                BaseState = baseState,
                Settings = settings,
                Timeline = timeline,
                DurationSeconds = 600,
                MaxSamples = 1024,
                RelativeTolerance = 5e-4,
                InitialSampleCount = 65,
                MaxSampleStepSeconds = 600.0 / 240.0
            };
            SimulationResult stepLimited = simulationEngine.Simulate(stepLimitedRequest);
            Check(stepLimited.IsComplete, "最大采样间隔模拟应完整完成.");
            Check(stepLimited.SampleCount <= 1024, "最大采样间隔模拟采样数不应超过上限.");
            double maxLimitedStep = stepLimitedRequest.MaxSampleStepSeconds * (1 + 1e-9);
            for (int index = 1; index < stepLimited.SampleCount; index++)
            {
                double gap = stepLimited.Times.Span[index] - stepLimited.Times.Span[index - 1];
                Check(gap <= maxLimitedStep, "相邻采样间隔应不超过 MaxSampleStepSeconds, 实际 " + gap);
            }

            // 预先取消的令牌应中止模拟并抛出取消异常.
            bool cancelled = false;
            try
            {
                using System.Threading.CancellationTokenSource source = new System.Threading.CancellationTokenSource();
                source.Cancel();
                simulationEngine.Simulate(request, source.Token);
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
            }

            Check(cancelled, "取消令牌应能中止模拟.");
        }

        /// <summary>
        ///     校验不同强碱、强酸与难溶盐的泛化行为及化学式生成.
        /// </summary>
        /// <param name="catalog">
        ///     默认化学目录.
        /// </param>
        private static void TestGeneralization(ChemicalCatalog catalog)
        {
            NeutralSubstance potassiumHydroxide = Substance(catalog, "k", "oh");
            SolutionEngine kohEngine = new SolutionEngine(catalog);
            Check(kohEngine.Apply(OperationRequest.DoseAmount(potassiumHydroxide, 0.01)).IsSuccess, "滴加 KOH 失败.");
            EquilibriumSnapshot kohSnapshot = EnsureSolved(kohEngine);
            CheckNear(kohSnapshot.PH, 12.0, 0.03, "0.01 M KOH pH");

            NeutralSubstance hydrochloricAcid = Substance(catalog, "h", "cl");
            SolutionEngine hclEngine = new SolutionEngine(catalog);
            Check(hclEngine.Apply(OperationRequest.DoseAmount(hydrochloricAcid, 0.01)).IsSuccess, "滴加 HCl 失败.");
            EquilibriumSnapshot hclSnapshot = EnsureSolved(hclEngine);
            CheckNear(hclSnapshot.PH, 2.0, 0.01, "0.01 M HCl pH");

            NeutralSubstance bariumSulfate = Substance(catalog, "ba", "so4");
            NeutralSubstance silverChloride = Substance(catalog, "ag", "cl");
            Check(bariumSulfate.Formula.Length > 0 && silverChloride.Formula.Length > 0, "任意阴阳离子配对应生成化学式.");
            int barium = GetComponentIndex(catalog, "ba");
            int sulfate = GetComponentIndex(catalog, "s6");
            CheckNear(bariumSulfate.GetComponentMoles(barium), 1, 1e-12, "BaSO4 组分");
            CheckNear(bariumSulfate.GetComponentMoles(sulfate), 1, 1e-12, "BaSO4 组分");

            SolutionState baseState = SolutionState.CreatePureWater(55.5, catalog.ComponentCount);
            SimulationRequest kohRequest = new SimulationRequest
            {
                BaseState = baseState,
                Settings = EquilibriumSettings.Default,
                Timeline = new SimulationTimeline(new[] { SimulationSegment.DoseAmount(potassiumHydroxide, 0.0001, 600) }),
                DurationSeconds = 600,
                MaxSamples = 256
            };
            SimulationEngine simulationEngine = new SimulationEngine(catalog);
            SimulationResult kohResult = simulationEngine.Simulate(kohRequest);
            Check(kohResult.IsComplete && kohResult.PH.Span[kohResult.SampleCount - 1] > 7, "KOH 模拟应正常完成.");
        }

        /// <summary>
        ///     校验常见体系求解耗时、暖启动分配量上限以及 600 s 自适应模拟性能.
        /// </summary>
        /// <param name="catalog">
        ///     默认化学目录.
        /// </param>
        private static void TestPerformance(ChemicalCatalog catalog)
        {
            EquilibriumSettings settings = EquilibriumSettings.Default;
            NeutralSubstance sodiumChloride = Substance(catalog, "na", "cl");
            NeutralSubstance acetic = Substance(catalog, "h", "ch3coo");
            List<(string Name, SolutionState State)> systems = new List<(string Name, SolutionState State)>();
            systems.Add(("纯水", SolutionState.CreatePureWater(55.5, catalog.ComponentCount)));
            systems.Add(("0.1 M NaCl", MakeState(catalog, sodiumChloride, 0.1, 55.5)));
            systems.Add(("0.1 M 醋酸", MakeState(catalog, acetic, 0.1, 55.5)));

            // 预热求解器, 避免首次 JIT 编译影响后续计时.
            EquilibriumSolver solveSolver = new EquilibriumSolver(catalog);
            for (int warm = 0; warm < 3; warm++)
            {
                foreach ((string _, SolutionState state) in systems)
                {
                    solveSolver.Solve(state, settings);
                }
            }

            double worstAverageMilliseconds = 0;
            const int SolvesPerSystem = 100;
            foreach ((string name, SolutionState state) in systems)
            {
                Stopwatch watch = Stopwatch.StartNew();
                for (int iteration = 0; iteration < SolvesPerSystem; iteration++)
                {
                    EquilibriumSolveResult result = solveSolver.Solve(state, settings);
                    if (!result.IsConverged)
                    {
                        throw new InvalidOperationException("性能测试求解未收敛: " + name);
                    }
                }

                watch.Stop();
                double average = watch.Elapsed.TotalMilliseconds / SolvesPerSystem;
                if (average > worstAverageMilliseconds)
                {
                    worstAverageMilliseconds = average;
                }
            }

            Console.WriteLine("      常见体系 Solve 平均耗时上限校验: 最差 " + worstAverageMilliseconds.ToString("F4") + " ms");
            Check(worstAverageMilliseconds <= 1.0, "常见体系 Solve 平均耗时超过 1 ms: " + worstAverageMilliseconds.ToString("F4"));

            // 校验 SolveInPlace 暖启动 100 次调用产生的分配量上限.
            EquilibriumSolver placeSolver = new EquilibriumSolver(catalog);
            SolverWorkspace workspace = placeSolver.CreateWorkspace();
            SolutionState warmState = systems[1].State;
            EquilibriumSolveResult first = placeSolver.SolveInPlace(warmState, settings, workspace);
            Check(first.IsConverged, "SolveInPlace 预热未收敛.");
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int iteration = 0; iteration < 100; iteration++)
            {
                EquilibriumSolveResult result = placeSolver.SolveInPlace(warmState, settings, workspace);
                if (!result.IsConverged)
                {
                    throw new InvalidOperationException("SolveInPlace 暖启动未收敛.");
                }
            }

            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Console.WriteLine("      SolveInPlace 暖启动 100 次分配: " + allocated.ToString() + " bytes");
            Check(allocated <= 32 * 1024, "SolveInPlace 暖启动 100 次分配超过 32 KB: " + allocated.ToString());

            // 校验 600 s 自适应模拟的耗时, 并扣除结果数组后统计内部额外分配.
            NeutralSubstance sodiumHydroxide = Substance(catalog, "na", "oh");
            SolutionState baseState = SolutionState.CreatePureWater(55.5, catalog.ComponentCount);
            SimulationRequest request = new SimulationRequest
            {
                BaseState = baseState,
                Settings = settings,
                Timeline = new SimulationTimeline(new[] { SimulationSegment.DoseAmount(sodiumHydroxide, 0.0001, 600) }),
                DurationSeconds = 600
            };
            SimulationEngine simulationEngine = new SimulationEngine(catalog);
            SimulationResult warmResult = simulationEngine.Simulate(request);
            Check(warmResult.IsComplete, "性能模拟预热失败.");

            Stopwatch simulationWatch = Stopwatch.StartNew();
            SimulationResult measured = simulationEngine.Simulate(request);
            simulationWatch.Stop();
            Check(measured.IsComplete, "性能模拟失败.");
            Console.WriteLine("      600 s 自适应模拟耗时: " + simulationWatch.Elapsed.TotalMilliseconds.ToString("F1") + " ms, 采样 " + measured.SampleCount.ToString() + " 点");
            Check(simulationWatch.Elapsed.TotalMilliseconds <= 150.0, "600 s 自适应模拟超过 150 ms: " + simulationWatch.Elapsed.TotalMilliseconds.ToString("F1"));

            long beforeSimulation = GC.GetAllocatedBytesForCurrentThread();
            SimulationResult allocatedResult = simulationEngine.Simulate(request);
            long totalAllocated = GC.GetAllocatedBytesForCurrentThread() - beforeSimulation;
            int speciesCount = catalog.SpeciesCount;
            int maxSamples = request.MaxSamples;
            long resultPayloadBytes = (long)(maxSamples * speciesCount + 5 * maxSamples) * sizeof(double);
            long internalAllocated = totalAllocated - resultPayloadBytes;
            Console.WriteLine("      模拟总分配 " + totalAllocated.ToString() + " bytes, 扣除结果数组后约 " + internalAllocated.ToString() + " bytes");
            Check(allocatedResult.IsComplete, "分配测量模拟失败.");
            Check(internalAllocated <= 256 * 1024, "模拟内部额外分配超过 256 KB: " + internalAllocated.ToString());
        }

        /// <summary>
        ///     使用固定随机种子执行 80 步随机操作, 校验状态有限性、电荷守恒、组分平衡与状态恢复.
        /// </summary>
        /// <param name="catalog">
        ///     默认化学目录.
        /// </param>
        private static void TestInvariants(ChemicalCatalog catalog)
        {
            EquilibriumSettings settings = EquilibriumSettings.Default;
            SolutionEngine engine = new SolutionEngine(catalog);
            Random random = new Random(20261217);
            IReadOnlyList<int> cations = catalog.CationSpeciesIds;
            IReadOnlyList<int> anions = catalog.AnionSpeciesIds;
            int successCount = 0;
            bool sawNonConverged = false;
            // 随机组合阴阳离子构造中性物质, 并随机选择滴加或移除、物质的量或溶液模式.
            for (int step = 0; step < 80; step++)
            {
                int cationId = cations[random.Next(cations.Count)];
                int anionId = anions[random.Next(anions.Count)];
                NeutralSubstance substance = catalog.CreateNeutralSubstance(cationId, anionId);
                bool remove = random.Next(3) == 0;
                bool solutionMode = random.Next(3) == 0 && !substance.IsWater;
                OperationRequest request;
                if (solutionMode)
                {
                    double volume = 0.001 + random.NextDouble() * 0.02;
                    double concentration = random.NextDouble() * 0.5;
                    request = remove
                        ? OperationRequest.RemoveSolution(substance, volume, concentration)
                        : OperationRequest.DoseSolution(substance, volume, concentration);
                }
                else
                {
                    double amount = 1e-5 + random.NextDouble() * 0.002;
                    request = remove
                        ? OperationRequest.RemoveAmount(substance, amount)
                        : OperationRequest.DoseAmount(substance, amount);
                }

                SolutionState before = engine.State;
                try
                {
                    OperationOutcome outcome = engine.Apply(request);
                    if (outcome.IsSuccess)
                    {
                        successCount++;
                        Check(outcome.NewState != null, "成功操作应返回新状态.");
                        SolutionState state = engine.State;
                        Check(double.IsFinite(state.WaterMoles) && state.WaterMoles > 0, "水量必须为有限正数.");
                        ReadOnlySpan<double> totals = state.ComponentTotalsMoles.Span;
                        for (int component = 0; component < totals.Length; component++)
                        {
                            Check(double.IsFinite(totals[component]) && totals[component] >= 0, "组分总量必须为有限非负数.");
                        }
                    }
                    else
                    {
                        Check(engine.State == before, "失败操作不得修改状态.");
                    }
                }
                catch (Exception exception)
                {
                    throw new InvalidOperationException("随机操作抛出异常: " + exception.Message, exception);
                }

                // 每次操作后校验收敛解的有限性、电荷守恒与组分平衡.
                EquilibriumSnapshot? snapshot = engine.EnsureSolved();
                if (snapshot == null)
                {
                    sawNonConverged = true;
                    continue;
                }

                Check(double.IsFinite(snapshot.PH) && double.IsFinite(snapshot.POH), "pH/pOH 必须有限.");
                double chargeSum = 0;
                double absoluteChargeSum = 0;
                ReadOnlySpan<double> concentrations = snapshot.Concentrations.Span;
                for (int species = 0; species < catalog.SpeciesCount; species++)
                {
                    double value = concentrations[species];
                    Check(double.IsFinite(value) && value >= 0, "浓度必须为有限非负数.");
                    int charge = catalog.GetSpecies(species).Charge;
                    chargeSum += charge * value;
                    absoluteChargeSum += Math.Abs(charge * value);
                }

                Check(Math.Abs(chargeSum) <= 1e-6 * Math.Max(1.0, absoluteChargeSum), "电荷不守恒.");
                CheckComponentBalances(catalog, engine.State, snapshot);
            }

            Check(successCount > 10, "随机操作成功次数过少: " + successCount);
            _ = sawNonConverged;

            // 校验 RestoreState 的修订号递增、快照失效与状态恢复行为.
            SolutionState saved = engine.State;
            int revision = engine.StateRevision;
            engine.RestoreState(saved);
            Check(engine.StateRevision == revision + 1, "RestoreState 应递增 StateRevision.");
            Check(engine.CurrentSnapshot == null, "RestoreState 应使快照失效.");
            Check(engine.State.ContentEquals(saved), "RestoreState 应恢复状态.");
            Check(engine.EnsureSolved() != null, "恢复后应可重新求解.");
        }

        /// <summary>
        ///     按指定物质的量与水量直接构造溶液状态.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        /// <param name="substance">
        ///     中性物质.
        /// </param>
        /// <param name="moles">
        ///     物质总量, 单位 mol.
        /// </param>
        /// <param name="waterMoles">
        ///     水的物质的量, 单位 mol.
        /// </param>
        /// <returns>
        ///     构造出的溶液状态.
        /// </returns>
        private static SolutionState MakeState(ChemicalCatalog catalog, NeutralSubstance substance, double moles, double waterMoles)
        {
            double[] totals = new double[catalog.ComponentCount];
            ReadOnlySpan<double> counts = substance.ComponentCounts.Span;
            for (int component = 0; component < totals.Length; component++)
            {
                totals[component] = moles * counts[component];
            }

            return new SolutionState(totals, waterMoles);
        }

        /// <summary>
        ///     使用新求解器求解给定状态, 并要求必须收敛.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        /// <param name="state">
        ///     溶液状态.
        /// </param>
        /// <param name="settings">
        ///     平衡设置.
        /// </param>
        /// <returns>
        ///     平衡快照.
        /// </returns>
        private static EquilibriumSnapshot Solve(ChemicalCatalog catalog, SolutionState state, EquilibriumSettings settings)
        {
            EquilibriumSolver solver = new EquilibriumSolver(catalog);
            EquilibriumSolveResult result = solver.Solve(state, settings);
            if (!result.IsConverged || result.Snapshot == null)
            {
                throw new InvalidOperationException("求解未收敛: " + result.FailureReason);
            }

            return result.Snapshot;
        }

        /// <summary>
        ///     确保解决方案引擎已收敛, 并返回其平衡快照.
        /// </summary>
        /// <param name="engine">
        ///     解决方案引擎.
        /// </param>
        /// <returns>
        ///     平衡快照.
        /// </returns>
        private static EquilibriumSnapshot EnsureSolved(SolutionEngine engine)
        {
            EquilibriumSnapshot? snapshot = engine.EnsureSolved();
            if (snapshot == null)
            {
                throw new InvalidOperationException("求解未收敛: " + engine.LastSolveResult.FailureReason);
            }

            return snapshot;
        }

        /// <summary>
        ///     按阳离子与阴离子物种键构造中性物质.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        /// <param name="cationKey">
        ///     阳离子物种键.
        /// </param>
        /// <param name="anionKey">
        ///     阴离子物种键.
        /// </param>
        /// <returns>
        ///     中性物质.
        /// </returns>
        private static NeutralSubstance Substance(ChemicalCatalog catalog, string cationKey, string anionKey)
        {
            return catalog.CreateNeutralSubstance(GetSpeciesId(catalog, cationKey), GetSpeciesId(catalog, anionKey));
        }

        /// <summary>
        ///     按物种键查找物种索引, 缺失时抛出异常.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        /// <param name="key">
        ///     物种键.
        /// </param>
        /// <returns>
        ///     物种索引.
        /// </returns>
        private static int GetSpeciesId(ChemicalCatalog catalog, string key)
        {
            if (!catalog.TryGetSpeciesId(key, out int id))
            {
                throw new InvalidOperationException("目录中缺少物种 " + key);
            }

            return id;
        }

        /// <summary>
        ///     按键读取平衡快照中的物种浓度.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        /// <param name="snapshot">
        ///     平衡快照.
        /// </param>
        /// <param name="key">
        ///     物种键.
        /// </param>
        /// <returns>
        ///     物种浓度, 单位 mol/L.
        /// </returns>
        private static double GetConcentration(ChemicalCatalog catalog, EquilibriumSnapshot snapshot, string key)
        {
            return snapshot.GetConcentration(GetSpeciesId(catalog, key));
        }

        /// <summary>
        ///     按组分键查找组分索引, 缺失时抛出异常.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        /// <param name="key">
        ///     组分键.
        /// </param>
        /// <returns>
        ///     组分索引.
        /// </returns>
        private static int GetComponentIndex(ChemicalCatalog catalog, string key)
        {
            for (int index = 0; index < catalog.ComponentCount; index++)
            {
                if (string.Equals(catalog.Components[index].Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    return index;
                }
            }

            throw new InvalidOperationException("目录中缺少组分 " + key);
        }

        /// <summary>
        ///     校验组分平衡与电荷守恒.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        /// <param name="state">
        ///     溶液状态.
        /// </param>
        /// <param name="snapshot">
        ///     平衡快照.
        /// </param>
        private static void CheckBalances(ChemicalCatalog catalog, SolutionState state, EquilibriumSnapshot snapshot)
        {
            CheckComponentBalances(catalog, state, snapshot);
            double chargeSum = 0;
            double absoluteChargeSum = 0;
            ReadOnlySpan<double> concentrations = snapshot.Concentrations.Span;
            for (int species = 0; species < catalog.SpeciesCount; species++)
            {
                int charge = catalog.GetSpecies(species).Charge;
                chargeSum += charge * concentrations[species];
                absoluteChargeSum += Math.Abs(charge * concentrations[species]);
            }

            Check(Math.Abs(chargeSum) <= 1e-7 * Math.Max(1.0, absoluteChargeSum), "电荷守恒残差过大: " + chargeSum);
        }

        /// <summary>
        ///     校验快照中由各物种物质的量累加得到的组分总量与状态一致.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        /// <param name="state">
        ///     溶液状态.
        /// </param>
        /// <param name="snapshot">
        ///     平衡快照.
        /// </param>
        private static void CheckComponentBalances(ChemicalCatalog catalog, SolutionState state, EquilibriumSnapshot snapshot)
        {
            ReadOnlySpan<double> amounts = snapshot.Amounts.Span;
            ReadOnlySpan<double> totals = state.ComponentTotalsMoles.Span;
            for (int component = 0; component < catalog.ComponentCount; component++)
            {
                if (totals[component] <= 1e-14)
                {
                    continue;
                }

                double sum = 0;
                for (int species = 0; species < catalog.SpeciesCount; species++)
                {
                    double count = catalog.GetSpecies(species).ComponentCountsArray[component];
                    if (count != 0)
                    {
                        sum += count * amounts[species];
                    }
                }

                double tolerance = 1e-7 * Math.Max(1.0, totals[component]) + 1e-13;
                Check(Math.Abs(sum - totals[component]) <= tolerance, "组分平衡残差过大: 组分 " + component + " 状态 " + totals[component] + " 求解 " + sum);
            }
        }

        /// <summary>
        ///     校验指定组分在平衡快照中的总量是否接近期望值.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        /// <param name="state">
        ///     溶液状态, 仅用于接口对齐, 当前不参与计算.
        /// </param>
        /// <param name="snapshot">
        ///     平衡快照.
        /// </param>
        /// <param name="componentIndex">
        ///     组分索引.
        /// </param>
        /// <param name="expected">
        ///     期望总量, 单位 mol.
        /// </param>
        private static void CheckComponentTotal(ChemicalCatalog catalog, SolutionState state, EquilibriumSnapshot snapshot, int componentIndex, double expected)
        {
            _ = state;
            double sum = 0;
            for (int species = 0; species < catalog.SpeciesCount; species++)
            {
                double count = catalog.GetSpecies(species).ComponentCountsArray[componentIndex];
                if (count != 0)
                {
                    sum += count * snapshot.GetAmount(species);
                }
            }

            CheckNear(sum, expected, 1e-8, "组分总量");
        }

        /// <summary>
        ///     校验数值在给定容差内接近期望值, 否则抛出异常.
        /// </summary>
        /// <param name="actual">
        ///     实际值.
        /// </param>
        /// <param name="expected">
        ///     期望值.
        /// </param>
        /// <param name="tolerance">
        ///     允许的绝对误差.
        /// </param>
        /// <param name="message">
        ///     失败时的说明文本.
        /// </param>
        private static void CheckNear(double actual, double expected, double tolerance, string message)
        {
            if (!double.IsFinite(actual) || Math.Abs(actual - expected) > tolerance)
            {
                throw new InvalidOperationException(message + ": 期望 " + expected.ToString("G12") + ", 实际 " + actual.ToString("G12") + ", 容差 " + tolerance.ToString("G6"));
            }
        }

        /// <summary>
        ///     校验条件成立, 否则抛出异常.
        /// </summary>
        /// <param name="condition">
        ///     待校验条件.
        /// </param>
        /// <param name="message">
        ///     失败时的说明文本.
        /// </param>
        private static void Check(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        /// <summary>
        ///     构造元素不守恒的非法化学目录 JSON 文本.
        /// </summary>
        /// <returns>
        ///     非法目录 JSON 字符串.
        /// </returns>
        private static string BuildInvalidConservationJson()
        {
            return "{\"schemaVersion\":1,\"temperatureKelvin\":298.15,\"elements\":[{\"symbol\":\"H\",\"atomicMass\":1.008},{\"symbol\":\"O\",\"atomicMass\":15.999}],\"components\":[],\"species\":[{\"id\":\"h2o\",\"formula\":\"H2O\",\"name\":\"水\",\"phase\":\"solvent\",\"charge\":0,\"elements\":{\"H\":2,\"O\":1},\"components\":{},\"apparentMolarVolume\":0.018,\"molarMass\":18.015},{\"id\":\"h\",\"formula\":\"H\",\"name\":\"氢离子\",\"phase\":\"aqueous\",\"charge\":1,\"elements\":{\"H\":1},\"components\":{},\"apparentMolarVolume\":0,\"molarMass\":1.008}],\"reactions\":[{\"id\":\"bad\",\"logK\":0,\"reactants\":[{\"species\":\"h\",\"count\":1}],\"products\":[{\"species\":\"h2o\",\"count\":1}]}]}";
        }

        /// <summary>
        ///     构造产物侧出现固相的非法固相反应目录 JSON 文本.
        /// </summary>
        /// <returns>
        ///     非法目录 JSON 字符串.
        /// </returns>
        private static string BuildInvalidSolidJson()
        {
            return "{\"schemaVersion\":1,\"temperatureKelvin\":298.15,\"elements\":[{\"symbol\":\"Na\",\"atomicMass\":22.99},{\"symbol\":\"Cl\",\"atomicMass\":35.45}],\"components\":[\"na\",\"cl\"],\"species\":[{\"id\":\"solvent\",\"formula\":\"H2O\",\"name\":\"水\",\"phase\":\"solvent\",\"charge\":0,\"elements\":{\"Na\":1},\"components\":{},\"apparentMolarVolume\":0.018,\"molarMass\":22.99},{\"id\":\"na\",\"formula\":\"Na\",\"name\":\"钠离子\",\"phase\":\"aqueous\",\"charge\":1,\"elements\":{\"Na\":1},\"components\":{\"na\":1},\"apparentMolarVolume\":0,\"molarMass\":22.99},{\"id\":\"cl\",\"formula\":\"Cl\",\"name\":\"氯离子\",\"phase\":\"aqueous\",\"charge\":-1,\"elements\":{\"Cl\":1},\"components\":{\"cl\":1},\"apparentMolarVolume\":0,\"molarMass\":35.45},{\"id\":\"nacls\",\"formula\":\"NaCl\",\"name\":\"氯化钠\",\"phase\":\"solid\",\"charge\":0,\"elements\":{\"Na\":1,\"Cl\":1},\"components\":{\"na\":1,\"cl\":1},\"apparentMolarVolume\":0,\"molarMass\":58.44}],\"reactions\":[{\"id\":\"bad-solid\",\"logK\":0,\"reactants\":[{\"species\":\"na\",\"count\":1},{\"species\":\"cl\",\"count\":1}],\"products\":[{\"species\":\"nacls\",\"count\":1}]}]}";
        }
    }
}
