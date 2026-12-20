using System;
using System.Collections.Generic;

namespace HydroLibra.Simulation
{
    /// <summary>
    ///     按顺序拼接的模拟时间线.
    /// </summary>
    public sealed class SimulationTimeline
    {
        private readonly SimulationSegment[] segments;

        /// <summary>
        ///     由片段集合构造时间线.
        /// </summary>
        /// <param name="segments">
        ///     时间线片段.
        /// </param>
        public SimulationTimeline(IEnumerable<SimulationSegment> segments)
        {
            ArgumentNullException.ThrowIfNull(segments);
            List<SimulationSegment> list = new List<SimulationSegment>();
            double total = 0;
            foreach (SimulationSegment segment in segments)
            {
                if (segment == null)
                {
                    throw new ArgumentException("时间线片段不能为 null.", nameof(segments));
                }

                if (!double.IsFinite(segment.DurationSeconds) || segment.DurationSeconds < 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(segments), "时间线片段时长必须为有限非负数.");
                }

                list.Add(segment);
                total += segment.DurationSeconds;
                if (!double.IsFinite(total))
                {
                    throw new ArgumentOutOfRangeException(nameof(segments), "时间线总时长溢出.");
                }
            }

            this.segments = list.ToArray();
            TotalDurationSeconds = total;
        }

        /// <summary>
        ///     空前时间线.
        /// </summary>
        public static SimulationTimeline Empty { get; } = new SimulationTimeline(Array.Empty<SimulationSegment>());

        /// <summary>
        ///     片段只读列表.
        /// </summary>
        public IReadOnlyList<SimulationSegment> Segments => segments;

        /// <summary>
        ///     各段时长之和, 单位 s.
        /// </summary>
        public double TotalDurationSeconds { get; }
    }
}
