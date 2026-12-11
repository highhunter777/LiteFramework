using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.Core.Boot
{
    /// <summary>
    /// 按注册顺序执行应用启动步骤。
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
                await step.ExecuteAsync(ct);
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
