namespace HydroLibra.Chemistry
{
    /// <summary>
    ///     守恒组分池信息.
    /// </summary>
    public sealed class ComponentInfo
    {
        internal ComponentInfo(int index, string id)
        {
            Index = index;
            Id = id;
            Key = id;
        }

        /// <summary>
        ///     组分在目录中的整数索引.
        /// </summary>
        public int Index { get; }

        /// <summary>
        ///     组分标识字符串.
        /// </summary>
        public string Id { get; }

        /// <summary>
        ///     组分稳定键.
        /// </summary>
        public string Key { get; }
    }
}
