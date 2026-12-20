using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace HydroLibra.Controls
{
    /// <summary>
    ///     为 TextBlock 附加富文本渲染: 将 Unicode 上下标转换为真实的下标 / 上标排版片段.
    /// </summary>
    public sealed class RichTextHelper : AvaloniaObject
    {
        /// <summary>
        ///     含 Unicode 上下标的文本.
        /// </summary>
        public static readonly AttachedProperty<string?> RichTextProperty =
            AvaloniaProperty.RegisterAttached<RichTextHelper, TextBlock, string?>("RichText");

        // TextBlock 到富文本片段状态的弱引用映射.
        private static readonly ConditionalWeakTable<TextBlock, RichTextState> Attached = new ConditionalWeakTable<TextBlock, RichTextState>();

        /// <summary>
        ///     静态构造函数: 注册附加富文本属性变更处理器.
        /// </summary>
        static RichTextHelper()
        {
            RichTextProperty.Changed.AddClassHandler<TextBlock>(OnRichTextChanged);
        }

        /// <summary>
        ///     获取附加富文本.
        /// </summary>
        /// <param name="block">
        ///     文本块.
        /// </param>
        /// <returns>
        ///     富文本.
        /// </returns>
        public static string? GetRichText(TextBlock block)
        {
            return block.GetValue(RichTextProperty);
        }

        /// <summary>
        ///     设置附加富文本.
        /// </summary>
        /// <param name="block">
        ///     文本块.
        /// </param>
        /// <param name="value">
        ///     富文本.
        /// </param>
        public static void SetRichText(TextBlock block, string? value)
        {
            block.SetValue(RichTextProperty, value);
        }

        /// <summary>
        ///     富文本属性变化时取得或创建状态, 首次附加时监听字体属性变化并重建排版片段.
        /// </summary>
        /// <param name="block">
        ///     目标文本块.
        /// </param>
        /// <param name="change">
        ///     属性变化参数.
        /// </param>
        private static void OnRichTextChanged(TextBlock block, AvaloniaPropertyChangedEventArgs change)
        {
            if (!Attached.TryGetValue(block, out RichTextState? state))
            {
                state = new RichTextState();
                Attached.Add(block, state);
                block.PropertyChanged += OnTextBlockPropertyChanged;
            }

            Rebuild(block, state, change.GetNewValue<string?>());
        }

        /// <summary>
        ///     监听文本块字号、字重、字体与前景色变化, 同步重建富文本片段以保持样式一致.
        /// </summary>
        /// <param name="sender">
        ///     事件源文本块.
        /// </param>
        /// <param name="e">
        ///     属性变化参数.
        /// </param>
        private static void OnTextBlockPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (sender is not TextBlock block)
            {
                return;
            }

            if (e.Property == TextBlock.FontSizeProperty ||
                e.Property == TextBlock.FontWeightProperty ||
                e.Property == TextBlock.FontFamilyProperty ||
                e.Property == TextBlock.ForegroundProperty)
            {
                if (Attached.TryGetValue(block, out RichTextState? state))
                {
                    Rebuild(block, state, GetRichText(block));
                }
            }
        }

        /// <summary>
        ///     把富文本按普通 / 下标 / 上标分段并复用或创建对应的内联 Run, 同时移除多余的旧片段.
        /// </summary>
        /// <param name="block">
        ///     目标文本块.
        /// </param>
        /// <param name="state">
        ///     文本块的富文本状态.
        /// </param>
        /// <param name="text">
        ///     含 Unicode 上下标的原始文本.
        /// </param>
        private static void Rebuild(TextBlock block, RichTextState state, string? text)
        {
            InlineCollection? inlines = block.Inlines;
            if (inlines == null)
            {
                return;
            }

            double baseSize = block.FontSize > 0 ? block.FontSize : 12;
            double smallSize = Math.Max(7.5, baseSize * 0.68);
            int runIndex = 0;
            if (!string.IsNullOrEmpty(text))
            {
                int index = 0;
                while (index < text!.Length)
                {
                    int kind = Classify(text[index]);
                    string segmentText;
                    if (kind == 0)
                    {
                        int start = index;
                        while (index < text.Length && Classify(text[index]) == 0)
                        {
                            index++;
                        }

                        segmentText = text.Substring(start, index - start);
                    }
                    else
                    {
                        StringBuilder builder = new StringBuilder();
                        while (index < text.Length && Classify(text[index]) == kind)
                        {
                            builder.Append(ConvertToAscii(text[index]));
                            index++;
                        }

                        segmentText = builder.ToString();
                    }

                    Run run = AcquireRun(state, inlines, runIndex++);
                    ApplyRun(run, block, segmentText, kind, baseSize, smallSize);
                }
            }

            if (runIndex == 0)
            {
                if (state.Runs.Count > 0)
                {
                    inlines.Clear();
                    state.Runs.Clear();
                }

                return;
            }

            while (state.Runs.Count > runIndex)
            {
                Run extra = state.Runs[state.Runs.Count - 1];
                state.Runs.RemoveAt(state.Runs.Count - 1);
                inlines.Remove(extra);
            }
        }

        /// <summary>
        ///     按索引获取已缓存的内联 Run, 不足时新建并追加到文本块的内联集合.
        /// </summary>
        /// <param name="state">
        ///     文本块的富文本状态.
        /// </param>
        /// <param name="inlines">
        ///     文本块的内联集合.
        /// </param>
        /// <param name="index">
        ///     片段索引.
        /// </param>
        /// <returns>
        ///     可复用的 Run 实例.
        /// </returns>
        private static Run AcquireRun(RichTextState state, InlineCollection inlines, int index)
        {
            if (index < state.Runs.Count)
            {
                return state.Runs[index];
            }

            Run run = new Run();
            state.Runs.Add(run);
            inlines.Add(run);
            return run;
        }

        /// <summary>
        ///     把文本与样式应用到 Run: 上下标使用较小字号, 并按片段类型设置基线对齐方式.
        /// </summary>
        /// <param name="run">
        ///     目标 Run.
        /// </param>
        /// <param name="block">
        ///     提供字体样式与前景色的文本块.
        /// </param>
        /// <param name="text">
        ///     片段文本.
        /// </param>
        /// <param name="kind">
        ///     片段类型: 0 普通, -1 下标, 1 上标.
        /// </param>
        /// <param name="baseSize">
        ///     普通片段字号.
        /// </param>
        /// <param name="smallSize">
        ///     上下标片段字号.
        /// </param>
        private static void ApplyRun(Run run, TextBlock block, string text, int kind, double baseSize, double smallSize)
        {
            if (text.Length == 0)
            {
                return;
            }

            run.Text = text;
            run.FontSize = kind == 0 ? baseSize : smallSize;
            run.FontWeight = block.FontWeight;
            run.FontFamily = block.FontFamily;
            run.Foreground = block.Foreground;
            run.BaselineAlignment = kind < 0 ? BaselineAlignment.Subscript : kind > 0 ? BaselineAlignment.Superscript : BaselineAlignment.Baseline;
        }

        /// <summary>
        ///     判断字符属于普通字符、Unicode 下标还是 Unicode 上标.
        /// </summary>
        /// <param name="character">
        ///     待判断字符.
        /// </param>
        /// <returns>
        ///     0 普通字符, -1 下标字符, 1 上标字符.
        /// </returns>
        private static int Classify(char character)
        {
            if ((character >= '₀' && character <= '₉') || character == '₊' || character == '₋')
            {
                return -1;
            }

            if ((character >= '⁰' && character <= '⁹') || character == '⁺' || character == '⁻' ||
                character == '²' || character == '³' || character == '¹')
            {
                return 1;
            }

            return 0;
        }

        /// <summary>
        ///     把 Unicode 上下标字符转换为对应的 ASCII 数字或正负号.
        /// </summary>
        /// <param name="character">
        ///     待转换字符.
        /// </param>
        /// <returns>
        ///     对应的 ASCII 字符, 非上下标字符原样返回.
        /// </returns>
        private static char ConvertToAscii(char character)
        {
            return character switch
            {
                '₀' or '⁰' => '0',
                '₁' or '¹' => '1',
                '₂' or '²' => '2',
                '₃' or '³' => '3',
                '₄' or '⁴' => '4',
                '₅' or '⁵' => '5',
                '₆' or '⁶' => '6',
                '₇' or '⁷' => '7',
                '₈' or '⁸' => '8',
                '₉' or '⁹' => '9',
                '₊' or '⁺' => '+',
                '₋' or '⁻' => '-',
                _ => character
            };
        }

        /// <summary>
        ///     单个 TextBlock 的富文本片段缓存, 保存按顺序复用的内联 Run.
        /// </summary>
        private sealed class RichTextState
        {
            /// <summary>
            ///     已创建并附加到文本块的内联 Run 列表.
            /// </summary>
            internal List<Run> Runs { get; } = new List<Run>();
        }
    }
}
