using Avalonia.Media;

namespace HydroLibra.Models
{
    /// <summary>
    ///     烧杯底部沉淀颜色层: 颜色与相对质量权重.
    /// </summary>
    /// <param name="Color">
    ///     沉淀颜色.
    /// </param>
    /// <param name="Weight">
    ///     相对厚度权重.
    /// </param>
    public readonly record struct PrecipitateLayer(Color Color, double Weight);
}
