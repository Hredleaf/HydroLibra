using System.Collections.Generic;
using Avalonia.Media;
using HydroLibra.Chemistry;
using HydroLibra.Services;

namespace HydroLibra.ViewModels
{
    /// <summary>
    ///     下拉框中的离子选项.
    /// </summary>
    public sealed class IonOptionViewModel
    {
        /// <summary>
        ///     构造离子选项.
        /// </summary>
        /// <param name="species">
        ///     物种信息.
        /// </param>
        public IonOptionViewModel(SpeciesInfo species)
        {
            SpeciesId = species.Index;
            Species = species;
            FormulaText = ChemicalTextFormatter.FormatSpecies(species);
            Name = species.Name;
            DisplayText = FormulaText;
            ToolTipText = FormulaText;
            ColorBrush = SpeciesColorPalette.GetBrush(species.Index);
            ColorHex = SpeciesColorPalette.GetHex(species.Index);
        }

        /// <summary>
        ///     物种索引.
        /// </summary>
        public int SpeciesId { get; }

        /// <summary>
        ///     物种信息.
        /// </summary>
        public SpeciesInfo Species { get; }

        /// <summary>
        ///     格式化化学式.
        /// </summary>
        public string FormulaText { get; }

        /// <summary>
        ///     中文名称.
        /// </summary>
        public string Name { get; }

        /// <summary>
        ///     下拉显示文本.
        /// </summary>
        public string DisplayText { get; }

        /// <summary>
        ///     提示文本.
        /// </summary>
        public string ToolTipText { get; }

        /// <summary>
        ///     离子属性配色画刷.
        /// </summary>
        public IBrush ColorBrush { get; }

        /// <summary>
        ///     离子属性配色十六进制.
        /// </summary>
        public string ColorHex { get; }

        /// <summary>
        ///     创建全部阳离子选项.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        /// <returns>
        ///     阳离子选项列表.
        /// </returns>
        public static List<IonOptionViewModel> CreateCations(ChemicalCatalog catalog)
        {
            List<IonOptionViewModel> options = new List<IonOptionViewModel>();
            foreach (int speciesId in catalog.CationSpeciesIds)
            {
                options.Add(new IonOptionViewModel(catalog.GetSpecies(speciesId)));
            }

            return options;
        }

        /// <summary>
        ///     创建全部阴离子选项.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        /// <returns>
        ///     阴离子选项列表.
        /// </returns>
        public static List<IonOptionViewModel> CreateAnions(ChemicalCatalog catalog)
        {
            List<IonOptionViewModel> options = new List<IonOptionViewModel>();
            foreach (int speciesId in catalog.AnionSpeciesIds)
            {
                options.Add(new IonOptionViewModel(catalog.GetSpecies(speciesId)));
            }

            return options;
        }

        /// <summary>
        ///     从目录推导默认水配对对应的阳离子与阴离子选项.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        /// <param name="cations">
        ///     阳离子选项列表.
        /// </param>
        /// <param name="anions">
        ///     阴离子选项列表.
        /// </param>
        /// <returns>
        ///     默认阳离子与阴离子选项.
        /// </returns>
        public static (IonOptionViewModel? Cation, IonOptionViewModel? Anion) FindDefaultPair
        (
            ChemicalCatalog catalog,
            IReadOnlyList<IonOptionViewModel> cations,
            IReadOnlyList<IonOptionViewModel> anions
        )
        {
            foreach (IonOptionViewModel cation in cations)
            {
                foreach (IonOptionViewModel anion in anions)
                {
                    NeutralSubstance substance = catalog.CreateNeutralSubstance(cation.SpeciesId, anion.SpeciesId);
                    if (substance.IsWater)
                    {
                        return (cation, anion);
                    }
                }
            }

            return (cations.Count > 0 ? cations[0] : null, anions.Count > 0 ? anions[0] : null);
        }
    }
}
