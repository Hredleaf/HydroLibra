using System;
using HydroLibra.Chemistry;
using HydroLibra.Chemistry.Activity;

namespace HydroLibra.Equilibrium
{
    /// <summary>
    ///     平衡求解器可复用工作区, 非线程安全.
    /// </summary>
    public sealed class SolverWorkspace
    {
        internal readonly ChemicalCatalog Catalog;
        internal readonly int SpeciesCount;
        internal readonly int DimensionCapacity;

        internal readonly int[] SpeciesCharge;
        internal readonly double[] SpeciesChargeSquared;
        internal readonly double[] SpeciesMolarVolume;

        internal readonly double[] Z;
        internal readonly double[] TrialZ;
        internal readonly double[] Residual;
        internal readonly double[] TrialResidual;
        internal readonly double[] Jacobian;
        internal readonly double[] LuMatrix;
        internal readonly int[] PivotIndices;
        internal readonly double[] Delta;

        internal readonly double[] ConcentrationActive;
        internal readonly double[] LnGammaActive;
        internal readonly double[] DLnGammaActive;
        internal readonly double[] ChargeActive;
        internal readonly double[] ChargeSquaredActive;
        internal readonly double[] MolarVolumeActive;
        internal readonly double[] ColdConcentration;
        internal readonly double[] ComponentTotalsActive;

        internal readonly bool[] SolidActiveFlag;
        internal readonly double[] SolidAmountsCandidate;
        internal readonly int[] SolidVariableLocalIndices;

        internal readonly double[] LastAqueousConcentrations;
        internal readonly double[] LastSolidAmounts;
        internal double LastVolume;
        internal bool HasLastSolution;
        internal ulong LastMask;

        internal readonly double[] OutputConcentrations;
        internal readonly double[] OutputActivities;
        internal readonly double[] OutputAmounts;

        internal ActivityModelKind CachedActivityKind;
        internal double CachedDaviesA;
        internal double CachedDaviesB;
        internal IActivityModel CachedActivityModel;
        internal bool HasCachedActivityModel;

        internal double ResultVolumeLiters;
        internal double ResultIonicStrength;
        internal double ResultPH;
        internal double ResultPOH;
        internal double ResultWaterMoles;
        internal int ResultIterationCount;
        internal double ResultMaxResidual;
        internal bool ResultIsConverged;
        internal string? ResultFailureReason;

        internal SolverWorkspace(ChemicalCatalog catalog)
        {
            Catalog = catalog;
            SpeciesCount = catalog.SpeciesCount;
            DimensionCapacity = SpeciesCount + 4;
            int speciesCapacity = DimensionCapacity;

            SpeciesCharge = new int[SpeciesCount];
            SpeciesChargeSquared = new double[SpeciesCount];
            SpeciesMolarVolume = new double[SpeciesCount];
            for (int index = 0; index < SpeciesCount; index++)
            {
                SpeciesInfo species = catalog.SpeciesArray[index];
                SpeciesCharge[index] = species.Charge;
                SpeciesChargeSquared[index] = species.Charge * species.Charge;
                SpeciesMolarVolume[index] = species.ApparentMolarVolumeLitersPerMole;
            }

            Z = new double[speciesCapacity];
            TrialZ = new double[speciesCapacity];
            Residual = new double[speciesCapacity];
            TrialResidual = new double[speciesCapacity];
            Jacobian = new double[DimensionCapacity * DimensionCapacity];
            LuMatrix = new double[DimensionCapacity * DimensionCapacity];
            PivotIndices = new int[DimensionCapacity];
            Delta = new double[speciesCapacity];

            ConcentrationActive = new double[speciesCapacity];
            LnGammaActive = new double[speciesCapacity];
            DLnGammaActive = new double[speciesCapacity];
            ChargeActive = new double[speciesCapacity];
            ChargeSquaredActive = new double[speciesCapacity];
            MolarVolumeActive = new double[speciesCapacity];
            ColdConcentration = new double[speciesCapacity];
            ComponentTotalsActive = new double[speciesCapacity];

            SolidActiveFlag = new bool[speciesCapacity];
            SolidAmountsCandidate = new double[speciesCapacity];
            SolidVariableLocalIndices = new int[speciesCapacity];

            LastAqueousConcentrations = new double[SpeciesCount];
            LastSolidAmounts = new double[SpeciesCount];

            OutputConcentrations = new double[SpeciesCount];
            OutputActivities = new double[SpeciesCount];
            OutputAmounts = new double[SpeciesCount];
            CachedActivityModel = IdealActivityModel.Instance;
        }

        /// <summary>
        ///     最近一次求解的物种浓度数组只读视图, 单位 mol/L.
        /// </summary>
        public ReadOnlyMemory<double> Concentrations => OutputConcentrations;

        /// <summary>
        ///     最近一次求解的物种活度数组只读视图.
        /// </summary>
        public ReadOnlyMemory<double> Activities => OutputActivities;

        /// <summary>
        ///     最近一次求解的物种物质的量数组只读视图, 单位 mol.
        /// </summary>
        public ReadOnlyMemory<double> Amounts => OutputAmounts;

        /// <summary>
        ///     最近一次求解的溶液体积, 单位 L.
        /// </summary>
        public double VolumeLiters => ResultVolumeLiters;

        /// <summary>
        ///     最近一次求解的离子强度, 单位 mol/L.
        /// </summary>
        public double IonicStrength => ResultIonicStrength;

        /// <summary>
        ///     最近一次求解的 pH.
        /// </summary>
        public double PH => ResultPH;

        /// <summary>
        ///     最近一次求解的 pOH.
        /// </summary>
        public double POH => ResultPOH;

        /// <summary>
        ///     最近一次求解的平衡是否收敛.
        /// </summary>
        public bool IsConverged => ResultIsConverged;

        /// <summary>
        ///     最近一次求解的失败原因.
        /// </summary>
        public string? FailureReason => ResultFailureReason;

        internal IActivityModel GetActivityModel(EquilibriumSettings settings)
        {
            if (settings.ActivityModel == ActivityModelKind.Ideal)
            {
                return IdealActivityModel.Instance;
            }

            if
            (
                !HasCachedActivityModel ||
                CachedActivityKind != settings.ActivityModel ||
                CachedDaviesA != settings.DaviesA ||
                CachedDaviesB != settings.DaviesB
            )
            {
                CachedActivityModel = new DaviesActivityModel(settings.DaviesA, settings.DaviesB);
                CachedActivityKind = settings.ActivityModel;
                CachedDaviesA = settings.DaviesA;
                CachedDaviesB = settings.DaviesB;
                HasCachedActivityModel = true;
            }

            return CachedActivityModel;
        }
    }
}
