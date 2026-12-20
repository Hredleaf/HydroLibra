using System;
using System.Collections.Generic;
using HydroLibra.Models;

namespace HydroLibra.Services
{
    /// <summary>
    ///     浓度表格全局共享列布局: 顺序、相对权重与可见性.
    /// </summary>
    public sealed class ConcentrationTableLayout
    {
        private static readonly ConcentrationColumnKind[] DefaultOrder =
        {
            ConcentrationColumnKind.Formula,
            ConcentrationColumnKind.Name,
            ConcentrationColumnKind.MolarConcentration,
            ConcentrationColumnKind.MoleAmount,
            ConcentrationColumnKind.Mass,
            ConcentrationColumnKind.MassFraction
        };

        private static readonly Dictionary<ConcentrationColumnKind, double> DefaultWeights = new Dictionary<ConcentrationColumnKind, double>
        {
            [ConcentrationColumnKind.Formula] = 1.2,
            [ConcentrationColumnKind.Name] = 1.0,
            [ConcentrationColumnKind.MolarConcentration] = 1.35,
            [ConcentrationColumnKind.MoleAmount] = 1.05,
            [ConcentrationColumnKind.Mass] = 1.0,
            [ConcentrationColumnKind.MassFraction] = 1.0
        };

        private readonly List<ConcentrationColumnKind> order;
        private readonly Dictionary<ConcentrationColumnKind, double> weights;
        private readonly HashSet<ConcentrationColumnKind> visibleColumns;

        /// <summary>
        ///     列布局变化事件.
        /// </summary>
        public event Action? Changed;

        /// <summary>
        ///     构造默认列布局.
        /// </summary>
        public ConcentrationTableLayout()
        {
            order = new List<ConcentrationColumnKind>();
            weights = new Dictionary<ConcentrationColumnKind, double>();
            visibleColumns = new HashSet<ConcentrationColumnKind>();
            ApplyDefault();
        }

        /// <summary>
        ///     全部列类型, 按默认顺序.
        /// </summary>
        public static IReadOnlyList<ConcentrationColumnKind> AllColumns => DefaultOrder;

        /// <summary>
        ///     按当前顺序返回可见列.
        /// </summary>
        /// <returns>
        ///     可见列列表.
        /// </returns>
        public List<ConcentrationColumnKind> GetVisibleColumns()
        {
            List<ConcentrationColumnKind> result = new List<ConcentrationColumnKind>();
            foreach (ConcentrationColumnKind kind in order)
            {
                if (visibleColumns.Contains(kind) || kind == ConcentrationColumnKind.Formula)
                {
                    result.Add(kind);
                }
            }

            return result;
        }

        /// <summary>
        ///     判断列是否可见.
        /// </summary>
        /// <param name="kind">
        ///     列类型.
        /// </param>
        /// <returns>
        ///     是否可见.
        /// </returns>
        public bool IsVisible(ConcentrationColumnKind kind)
        {
            return kind == ConcentrationColumnKind.Formula || visibleColumns.Contains(kind);
        }

        /// <summary>
        ///     获取列相对权重.
        /// </summary>
        /// <param name="kind">
        ///     列类型.
        /// </param>
        /// <returns>
        ///     相对权重.
        /// </returns>
        public double GetWeight(ConcentrationColumnKind kind)
        {
            return weights[kind];
        }

        /// <summary>
        ///     获取列最小宽度.
        /// </summary>
        /// <param name="kind">
        ///     列类型.
        /// </param>
        /// <returns>
        ///     最小宽度, 单位 px.
        /// </returns>
        public static double GetMinimumWidth(ConcentrationColumnKind kind)
        {
            return kind == ConcentrationColumnKind.Formula ? 96 :
                kind == ConcentrationColumnKind.Name ? 88 :
                96;
        }

        /// <summary>
        ///     获取列标题名称.
        /// </summary>
        /// <param name="kind">
        ///     列类型.
        /// </param>
        /// <returns>
        ///     列标题名称.
        /// </returns>
        public static string GetHeaderName(ConcentrationColumnKind kind)
        {
            return kind switch
            {
                ConcentrationColumnKind.Formula => "粒子",
                ConcentrationColumnKind.Name => "中文名称",
                ConcentrationColumnKind.MolarConcentration => "摩尔浓度",
                ConcentrationColumnKind.MassFraction => "质量分数",
                ConcentrationColumnKind.MoleAmount => "摩尔数",
                ConcentrationColumnKind.Mass => "质量",
                _ => string.Empty
            };
        }

        /// <summary>
        ///     获取列标题单位.
        /// </summary>
        /// <param name="kind">
        ///     列类型.
        /// </param>
        /// <returns>
        ///     单位文本.
        /// </returns>
        public static string GetHeaderUnit(ConcentrationColumnKind kind)
        {
            return kind switch
            {
                ConcentrationColumnKind.MolarConcentration => "mol·L⁻¹",
                ConcentrationColumnKind.MassFraction => "%",
                ConcentrationColumnKind.MoleAmount => "mol",
                ConcentrationColumnKind.Mass => "g",
                _ => string.Empty
            };
        }

        /// <summary>
        ///     获取完整列标题文本.
        /// </summary>
        /// <param name="kind">
        ///     列类型.
        /// </param>
        /// <returns>
        ///     列标题.
        /// </returns>
        public static string GetHeader(ConcentrationColumnKind kind)
        {
            string name = GetHeaderName(kind);
            string unit = GetHeaderUnit(kind);
            return unit.Length > 0 ? name + " (" + unit + ")" : name;
        }

        /// <summary>
        ///     计算可见列在指定可用宽度下的像素宽度.
        ///     可用宽度不小于最小宽度之和时精确填满可用宽度, 否则采用最小宽度并允许横向滚动.
        /// </summary>
        /// <param name="availableWidth">
        ///     表格可用宽度.
        /// </param>
        /// <returns>
        ///     与可见列顺序一致的宽度数组.
        /// </returns>
        public double[] ComputeWidths(double availableWidth)
        {
            List<ConcentrationColumnKind> columns = GetVisibleColumns();
            double[] widths = new double[columns.Count];
            double totalMinimum = 0;
            double totalWeight = 0;
            for (int index = 0; index < columns.Count; index++)
            {
                ConcentrationColumnKind kind = columns[index];
                totalMinimum += GetMinimumWidth(kind);
                totalWeight += Math.Max(0, weights[kind]);
            }

            if (!double.IsFinite(availableWidth) || availableWidth <= totalMinimum || totalWeight <= 0)
            {
                for (int index = 0; index < columns.Count; index++)
                {
                    widths[index] = GetMinimumWidth(columns[index]);
                }

                return widths;
            }

            double extra = availableWidth - totalMinimum;
            double assigned = 0;
            for (int index = 0; index < columns.Count; index++)
            {
                ConcentrationColumnKind kind = columns[index];
                double width = GetMinimumWidth(kind) + extra * Math.Max(0, weights[kind]) / totalWeight;
                widths[index] = width;
                assigned += width;
            }

            if (widths.Length > 0)
            {
                widths[widths.Length - 1] += availableWidth - assigned;
            }

            return widths;
        }

        /// <summary>
        ///     提交拖动边界后的相邻两列宽度, 并同步更新全部列权重.
        /// </summary>
        /// <param name="leftKind">
        ///     左列类型.
        /// </param>
        /// <param name="rightKind">
        ///     右列类型.
        /// </param>
        /// <param name="newLeftWidth">
        ///     左列新宽度.
        /// </param>
        /// <param name="newRightWidth">
        ///     右列新宽度.
        /// </param>
        /// <param name="availableWidth">
        ///     当前可用宽度.
        /// </param>
        /// <returns>
        ///     是否产生变化.
        /// </returns>
        public bool SetBoundaryWidths(ConcentrationColumnKind leftKind, ConcentrationColumnKind rightKind, double newLeftWidth, double newRightWidth, double availableWidth)
        {
            List<ConcentrationColumnKind> columns = GetVisibleColumns();
            double[] currentWidths = ComputeWidths(availableWidth);
            double totalMinimum = 0;
            for (int index = 0; index < columns.Count; index++)
            {
                totalMinimum += GetMinimumWidth(columns[index]);
            }

            if (availableWidth <= totalMinimum + 1e-6)
            {
                return false;
            }

            double leftMinimum = GetMinimumWidth(leftKind);
            double rightMinimum = GetMinimumWidth(rightKind);
            double pairTotal = 0;
            double currentLeft = 0;
            double currentRight = 0;
            for (int index = 0; index < columns.Count; index++)
            {
                if (columns[index] == leftKind)
                {
                    currentLeft = currentWidths[index];
                }
                else if (columns[index] == rightKind)
                {
                    currentRight = currentWidths[index];
                }
            }

            pairTotal = currentLeft + currentRight;
            double clampedLeft = Math.Clamp(newLeftWidth, leftMinimum, Math.Max(leftMinimum, pairTotal - rightMinimum));
            double clampedRight = pairTotal - clampedLeft;
            if (Math.Abs(clampedLeft - currentLeft) < 0.25 && Math.Abs(clampedRight - currentRight) < 0.25)
            {
                return false;
            }

            Dictionary<ConcentrationColumnKind, double> targetWidths = new Dictionary<ConcentrationColumnKind, double>();
            for (int index = 0; index < columns.Count; index++)
            {
                targetWidths[columns[index]] = currentWidths[index];
            }

            targetWidths[leftKind] = clampedLeft;
            targetWidths[rightKind] = clampedRight;
            ApplyWidthsAsWeights(columns, targetWidths);
            Changed?.Invoke();
            return true;
        }

        /// <summary>
        ///     按内容宽度自适应一列, 剩余宽度按权重分给其他可见列.
        /// </summary>
        /// <param name="kind">
        ///     列类型.
        /// </param>
        /// <param name="desiredWidth">
        ///     该列内容宽度.
        /// </param>
        /// <param name="availableWidth">
        ///     当前可用宽度.
        /// </param>
        public void AutoFitColumn(ConcentrationColumnKind kind, double desiredWidth, double availableWidth)
        {
            List<ConcentrationColumnKind> columns = GetVisibleColumns();
            if (columns.Count == 0 || !columns.Contains(kind))
            {
                return;
            }

            double totalMinimum = 0;
            double minimumOthers = 0;
            for (int index = 0; index < columns.Count; index++)
            {
                double minimum = GetMinimumWidth(columns[index]);
                totalMinimum += minimum;
                if (columns[index] != kind)
                {
                    minimumOthers += minimum;
                }
            }

            double effectiveAvailable = Math.Max(availableWidth, totalMinimum);
            double clampedDesired = Math.Clamp(desiredWidth, GetMinimumWidth(kind), Math.Max(GetMinimumWidth(kind), effectiveAvailable - minimumOthers));
            double remaining = effectiveAvailable - clampedDesired;
            double otherWeightTotal = 0;
            for (int index = 0; index < columns.Count; index++)
            {
                if (columns[index] != kind)
                {
                    otherWeightTotal += Math.Max(0, weights[columns[index]]);
                }
            }

            if (otherWeightTotal <= 0)
            {
                otherWeightTotal = columns.Count > 1 ? columns.Count - 1 : 1;
            }

            Dictionary<ConcentrationColumnKind, double> targetWidths = new Dictionary<ConcentrationColumnKind, double>();
            double extra = Math.Max(0, remaining - minimumOthers);
            for (int index = 0; index < columns.Count; index++)
            {
                ConcentrationColumnKind current = columns[index];
                if (current == kind)
                {
                    targetWidths[current] = clampedDesired;
                }
                else
                {
                    double weight = Math.Max(0, weights[current]);
                    double share = columns.Count > 1 && otherWeightTotal > 0 ? weight / otherWeightTotal : 0;
                    if (columns.Count > 1 && weight <= 0 && otherWeightTotal <= 0)
                    {
                        share = 1.0 / (columns.Count - 1);
                    }

                    targetWidths[current] = GetMinimumWidth(current) + extra * share;
                }
            }

            ApplyWidthsAsWeights(columns, targetWidths);
            Changed?.Invoke();
        }

        /// <summary>
        ///     设置列可见性; 粒子列始终可见.
        /// </summary>
        /// <param name="kind">
        ///     列类型.
        /// </param>
        /// <param name="isVisible">
        ///     是否可见.
        /// </param>
        public void SetVisibility(ConcentrationColumnKind kind, bool isVisible)
        {
            if (kind == ConcentrationColumnKind.Formula)
            {
                return;
            }

            bool changed = isVisible ? visibleColumns.Add(kind) : visibleColumns.Remove(kind);
            if (changed)
            {
                Changed?.Invoke();
            }
        }

        /// <summary>
        ///     在可见列中移动列的位置.
        /// </summary>
        /// <param name="fromVisibleIndex">
        ///     源可见列索引.
        /// </param>
        /// <param name="toVisibleIndex">
        ///     目标可见列索引.
        /// </param>
        public void MoveVisibleColumn(int fromVisibleIndex, int toVisibleIndex)
        {
            List<ConcentrationColumnKind> visible = GetVisibleColumns();
            if (fromVisibleIndex < 0 || fromVisibleIndex >= visible.Count || toVisibleIndex < 0 || toVisibleIndex >= visible.Count || fromVisibleIndex == toVisibleIndex)
            {
                return;
            }

            ConcentrationColumnKind moved = visible[fromVisibleIndex];
            visible.RemoveAt(fromVisibleIndex);
            visible.Insert(toVisibleIndex, moved);
            int pointer = 0;
            for (int index = 0; index < order.Count; index++)
            {
                if (visibleColumns.Contains(order[index]) || order[index] == ConcentrationColumnKind.Formula)
                {
                    order[index] = visible[pointer++];
                }
            }

            Changed?.Invoke();
        }

        /// <summary>
        ///     恢复默认列可见性、顺序与权重.
        /// </summary>
        public void ResetDefault()
        {
            ApplyDefault();
            Changed?.Invoke();
        }

        private void ApplyWidthsAsWeights(List<ConcentrationColumnKind> columns, Dictionary<ConcentrationColumnKind, double> targetWidths)
        {
            double totalExtra = 0;
            Dictionary<ConcentrationColumnKind, double> extra = new Dictionary<ConcentrationColumnKind, double>();
            for (int index = 0; index < columns.Count; index++)
            {
                ConcentrationColumnKind kind = columns[index];
                double value = Math.Max(0, targetWidths[kind] - GetMinimumWidth(kind));
                extra[kind] = value;
                totalExtra += value;
            }

            if (totalExtra <= 1e-9)
            {
                return;
            }

            for (int index = 0; index < columns.Count; index++)
            {
                ConcentrationColumnKind kind = columns[index];
                weights[kind] = extra[kind] / totalExtra;
            }
        }

        private void ApplyDefault()
        {
            order.Clear();
            order.AddRange(DefaultOrder);
            weights.Clear();
            foreach (KeyValuePair<ConcentrationColumnKind, double> pair in DefaultWeights)
            {
                weights[pair.Key] = pair.Value;
            }

            visibleColumns.Clear();
            foreach (ConcentrationColumnKind kind in DefaultOrder)
            {
                if (kind != ConcentrationColumnKind.Name)
                {
                    visibleColumns.Add(kind);
                }
            }
        }
    }
}
