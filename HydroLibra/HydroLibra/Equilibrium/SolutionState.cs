using System;

namespace HydroLibra.Equilibrium
{
    /// <summary>
    ///     溶液状态, 不可变值对象.
    /// </summary>
    public sealed class SolutionState
    {
        private readonly double[] componentTotalsMoles;
        private double waterMoles;
        private readonly bool isTransient;

        /// <summary>
        ///     由水量与组分总量构造状态.
        /// </summary>
        /// <param name="componentTotalsMoles">
        ///     各组分池总物质的量, 单位 mol.
        /// </param>
        /// <param name="waterMoles">
        ///     溶剂水物质的量, 单位 mol.
        /// </param>
        public SolutionState(ReadOnlySpan<double> componentTotalsMoles, double waterMoles)
        {
            if (!double.IsFinite(waterMoles) || waterMoles <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(waterMoles), "水量必须为有限正数.");
            }

            double[] copy = componentTotalsMoles.ToArray();
            for (int index = 0; index < copy.Length; index++)
            {
                double value = copy[index];
                if (!double.IsFinite(value))
                {
                    throw new ArgumentException("组分总量必须为有限数值.", nameof(componentTotalsMoles));
                }

                if (value < 0)
                {
                    if (value > -1e-12)
                    {
                        copy[index] = 0;
                    }
                    else
                    {
                        throw new ArgumentOutOfRangeException(nameof(componentTotalsMoles), "组分总量不得为负数.");
                    }
                }
            }

            this.componentTotalsMoles = copy;
            this.waterMoles = waterMoles;
        }

        internal SolutionState(int componentCount)
        {
            componentTotalsMoles = new double[componentCount];
            waterMoles = 1;
            isTransient = true;
        }

        internal void UpdateTransient(ReadOnlySpan<double> totals, double water)
        {
            if (!isTransient)
            {
                throw new InvalidOperationException("只能更新内部瞬态状态.");
            }

            totals.CopyTo(componentTotalsMoles);
            waterMoles = water;
        }

        /// <summary>
        ///     溶剂水物质的量, 单位 mol.
        /// </summary>
        public double WaterMoles => waterMoles;

        /// <summary>
        ///     各组分池总物质的量, 单位 mol.
        /// </summary>
        public ReadOnlyMemory<double> ComponentTotalsMoles => componentTotalsMoles;

        /// <summary>
        ///     获取指定组分的总物质的量.
        /// </summary>
        /// <param name="componentIndex">
        ///     组分索引.
        /// </param>
        /// <returns>
        ///     组分总量, 单位 mol.
        /// </returns>
        public double GetComponentMoles(int componentIndex)
        {
            if (componentIndex < 0 || componentIndex >= componentTotalsMoles.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(componentIndex), "组分索引超出范围.");
            }

            return componentTotalsMoles[componentIndex];
        }

        /// <summary>
        ///     返回仅改变水量的新状态.
        /// </summary>
        /// <param name="newWaterMoles">
        ///     新的水物质的量, 单位 mol.
        /// </param>
        /// <returns>
        ///     新状态.
        /// </returns>
        public SolutionState WithWaterMoles(double newWaterMoles)
        {
            return new SolutionState(componentTotalsMoles, newWaterMoles);
        }

        /// <summary>
        ///     返回仅改变组分总量的新状态.
        /// </summary>
        /// <param name="newComponentTotalsMoles">
        ///     新的组分总量数组.
        /// </param>
        /// <returns>
        ///     新状态.
        /// </returns>
        public SolutionState WithComponentTotals(ReadOnlySpan<double> newComponentTotalsMoles)
        {
            if (newComponentTotalsMoles.Length != componentTotalsMoles.Length)
            {
                throw new ArgumentException("组分总量数组长度不一致.", nameof(newComponentTotalsMoles));
            }

            return new SolutionState(newComponentTotalsMoles, waterMoles);
        }

        /// <summary>
        ///     判断两个状态的内容是否完全一致.
        /// </summary>
        /// <param name="other">
        ///     另一个状态.
        /// </param>
        /// <returns>
        ///     内容是否一致.
        /// </returns>
        public bool ContentEquals(SolutionState? other)
        {
            if (other == null)
            {
                return false;
            }

            if (ReferenceEquals(this, other))
            {
                return true;
            }

            if (waterMoles != other.waterMoles || componentTotalsMoles.Length != other.componentTotalsMoles.Length)
            {
                return false;
            }

            for (int index = 0; index < componentTotalsMoles.Length; index++)
            {
                if (componentTotalsMoles[index] != other.componentTotalsMoles[index])
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        ///     创建只有水、无其他组分的纯水状态.
        /// </summary>
        /// <param name="waterMoles">
        ///     水物质的量, 单位 mol.
        /// </param>
        /// <param name="componentCount">
        ///     组分总数.
        /// </param>
        /// <returns>
        ///     纯水状态.
        /// </returns>
        public static SolutionState CreatePureWater(double waterMoles, int componentCount = 0)
        {
            if (componentCount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(componentCount), "组分总数不得为负数.");
            }

            return new SolutionState(new double[componentCount], waterMoles);
        }

        /// <summary>
        ///     创建只有水、无其他组分的纯水状态.
        /// </summary>
        /// <param name="componentCount">
        ///     组分总数.
        /// </param>
        /// <param name="waterMoles">
        ///     水物质的量, 单位 mol.
        /// </param>
        /// <returns>
        ///     纯水状态.
        /// </returns>
        public static SolutionState CreatePureWater(int componentCount, double waterMoles)
        {
            return CreatePureWater(waterMoles, componentCount);
        }
    }
}
