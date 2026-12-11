// Responsibility: Runs boot steps in order with cancellation and weighted progress.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.Runtime.Boot
{
    /// <summary>冷启动管线的单个步骤。</summary>
    public interface IBootStep
    {
        string Name { get; }
        float Weight { get; }
        Task ExecuteAsync(CancellationToken ct);
    }

    /// <summary>
    /// 线性启动管线：按声明顺序执行全部步骤、汇报归一化进度（0..1）、记录已完成步骤名。
    /// 任一步取消或失败时立即中止并重抛，由调用方负责逆序回滚。
    /// </summary>
    public sealed class BootPipeline
    {
        private readonly IReadOnlyList<IBootStep> _steps;
        private readonly List<string> _completed = new List<string>();

        public BootPipeline(IReadOnlyList<IBootStep> steps)
        {
            if (steps == null) throw new ArgumentNullException(nameof(steps));
            var copy = new List<IBootStep>(steps);
            if (copy.Contains(null)) throw new ArgumentException("Boot steps cannot contain null.", nameof(steps));
            _steps = copy.AsReadOnly();
            CompletedSteps = _completed.AsReadOnly();
        }

        public IReadOnlyList<string> CompletedSteps { get; }

        public async Task RunAsync(IProgress<float> progress = null, CancellationToken ct = default)
        {
            _completed.Clear();
            ct.ThrowIfCancellationRequested();
            float totalWeight = 0f;
            for (int i = 0; i < _steps.Count; i++)
            {
                float w = _steps[i].Weight;
                if (w > 0f) totalWeight += w;
            }

            float completedWeight = 0f;
            progress?.Report(0f);

            for (int i = 0; i < _steps.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                IBootStep step = _steps[i];
                await step.ExecuteAsync(ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();

                _completed.Add(step.Name);
                if (totalWeight > 0f)
                {
                    if (step.Weight > 0f) completedWeight += step.Weight;
                    progress?.Report(Math.Min(1f, completedWeight / totalWeight));
                }
            }

            progress?.Report(1f);
        }
    }
}
