using System;
using System.Globalization;

namespace HydroLibra.Services
{
    /// <summary>
    ///     数值解析与显示格式化.
    /// </summary>
    public static class NumberFormatter
    {
        /// <summary>
        ///     解析普通小数或科学计数法数值.
        /// </summary>
        /// <param name="text">
        ///     输入文本.
        /// </param>
        /// <param name="value">
        ///     解析结果.
        /// </param>
        /// <returns>
        ///     是否解析成功且为有限值.
        /// </returns>
        public static bool TryParse(string? text, out double value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            string trimmed = text.Trim().Replace(" ", string.Empty).Replace("，", string.Empty);
            if
            (
                double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
                double.TryParse(trimmed, NumberStyles.Float, CultureInfo.CurrentCulture, out value)
            )
            {
                return double.IsFinite(value);
            }

            value = 0;
            return false;
        }

        /// <summary>
        ///     格式化约 4 位有效数字的数值.
        /// </summary>
        /// <param name="value">
        ///     数值.
        /// </param>
        /// <returns>
        ///     格式化文本.
        /// </returns>
        public static string Format(double value)
        {
            if (!double.IsFinite(value))
            {
                return "—";
            }

            if (value == 0)
            {
                return "0";
            }

            double absolute = Math.Abs(value);
            if (absolute >= 1e-3 && absolute < 1e4)
            {
                int decimals;
                if (absolute >= 1000)
                {
                    decimals = 1;
                }
                else if (absolute >= 100)
                {
                    decimals = 2;
                }
                else if (absolute >= 10)
                {
                    decimals = 2;
                }
                else if (absolute >= 1)
                {
                    decimals = 3;
                }
                else
                {
                    decimals = 4;
                }

                return value.ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            }

            return FormatScientific(value);
        }

        /// <summary>
        ///     以 1.234×10⁻⁵ 形式格式化科学计数法数值.
        /// </summary>
        /// <param name="value">
        ///     数值.
        /// </param>
        /// <returns>
        ///     格式化文本.
        /// </returns>
        public static string FormatScientific(double value)
        {
            if (!double.IsFinite(value))
            {
                return "—";
            }

            if (value == 0)
            {
                return "0";
            }

            double absolute = Math.Abs(value);
            int exponent = (int)Math.Floor(Math.Log10(absolute));
            double mantissa = value / Math.Pow(10, exponent);
            if (Math.Abs(mantissa) >= 10 - 1e-12)
            {
                mantissa /= 10;
                exponent++;
            }

            if (Math.Abs(mantissa) < 1 - 1e-12)
            {
                mantissa *= 10;
                exponent--;
            }

            string mantissaText = mantissa.ToString("F3", CultureInfo.InvariantCulture);
            string exponentText = ChemicalTextFormatter.ToSuperscript(exponent.ToString(CultureInfo.InvariantCulture));
            return mantissaText + "×10" + exponentText;
        }

        /// <summary>
        ///     固定小数位格式化 pH/pOH.
        /// </summary>
        /// <param name="value">
        ///     数值.
        /// </param>
        /// <returns>
        ///     格式化文本.
        /// </returns>
        public static string FormatPH(double value)
        {
            return double.IsFinite(value) ? value.ToString("F3", CultureInfo.InvariantCulture) : "—";
        }

        /// <summary>
        ///     固定三位小数格式化体积并带单位.
        /// </summary>
        /// <param name="value">
        ///     体积, 单位 L.
        /// </param>
        /// <returns>
        ///     格式化文本.
        /// </returns>
        public static string FormatVolume(double value)
        {
            return double.IsFinite(value) ? value.ToString("F3", CultureInfo.InvariantCulture) + " L" : "—";
        }

        /// <summary>
        ///     格式化质量分数百分比.
        /// </summary>
        /// <param name="value">
        ///     质量分数, 取值 0 到 1.
        /// </param>
        /// <returns>
        ///     格式化文本.
        /// </returns>
        public static string FormatPercent(double value)
        {
            return double.IsFinite(value) ? (value * 100).ToString("G4", CultureInfo.InvariantCulture) + "%" : "—";
        }
    }
}
