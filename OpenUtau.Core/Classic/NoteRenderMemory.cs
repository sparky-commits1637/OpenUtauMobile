using System;
using System.Collections.Concurrent;
using System.Threading;

namespace OpenUtau.Classic {
    /// <summary>
    /// 记住每个音符上一次渲染所用的音高与输出文件。预览时如果相邻音符只是边缘音高有极小变化，
    /// 就直接复用旧音频，不再重新重采样；导出期间始终精确渲染，不使用这里的记录。
    /// </summary>
    public static class NoteRenderMemory {
        /// <summary>某个音符上一次渲染的结果。</summary>
        public sealed record Entry(string File, int[] Pitches, ulong Shape);

        const int MaxEntries = 50000;
        static readonly ConcurrentDictionary<string, Entry> entries = new();
        static int exactDepth;

        /// <summary>当前是否处于必须精确渲染的范围内（例如导出）。</summary>
        public static bool IsExact => Volatile.Read(ref exactDepth) > 0;

        /// <summary>进入精确渲染范围；释放返回值时退出。可以嵌套。</summary>
        public static IDisposable BeginExact() {
            Interlocked.Increment(ref exactDepth);
            return new ExactScope();
        }

        sealed class ExactScope : IDisposable {
            int disposed;
            public void Dispose() {
                if (Interlocked.Exchange(ref disposed, 1) == 0) {
                    Interlocked.Decrement(ref exactDepth);
                }
            }
        }

        /// <summary>读取音符上一次的渲染记录。</summary>
        public static bool TryGet(string key, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out Entry entry) =>
            entries.TryGetValue(key, out entry);

        /// <summary>保存音符本次的渲染记录；记录过多时整体清空，避免内存无限增长。</summary>
        public static void Set(string key, Entry entry) {
            if (entries.Count > MaxEntries) {
                entries.Clear();
            }
            entries[key] = entry;
        }

        /// <summary>
        /// 判断新旧音高是否足够接近：中间部分必须完全一致，只有两端的变化允许不超过容差。
        /// 这样被直接编辑的音符（中间会变）总是重新渲染，只有受它波及的相邻音符才会被放过。
        /// </summary>
        public static bool WithinEdgeTolerance(int[] oldPitches, int[] newPitches, int toleranceCents) {
            if (toleranceCents <= 0 || oldPitches.Length != newPitches.Length || newPitches.Length == 0) {
                return false;
            }
            int n = newPitches.Length;
            int edge = Math.Max(2, n / 4);
            for (int i = 0; i < n; i++) {
                int diff = Math.Abs(oldPitches[i] - newPitches[i]);
                if (diff == 0) {
                    continue;
                }
                bool inEdge = i < edge || i >= n - edge;
                if (!inEdge || diff > toleranceCents) {
                    return false;
                }
            }
            return true;
        }
    }
}
