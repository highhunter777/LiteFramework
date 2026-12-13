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
            var weights = new float[_steps.Count];
            double totalWeight = 0;
            for (int i = 0; i < _steps.Count; i++)
            {
                float weight = _steps[i].Weight;
                if (float.IsNaN(weight) || float.IsPositiveInfinity(weight))
                    throw new ArgumentOutOfRangeException(nameof(IBootStep.Weight), "启动步骤的权重必须可归一化。");
                if (weight <= 0f) continue;
                weights[i] = weight;
                totalWeight += weight;
            }

            double completedWeight = 0;
            progress?.Report(0f);

            for (int i = 0; i < _steps.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                IBootStep step = _steps[i];
                await step.ExecuteAsync(ct);
                ct.ThrowIfCancellationRequested();

                _completed.Add(step.Name);
                if (weights[i] > 0f)
                {
                    completedWeight += weights[i];
                    progress?.Report((float)(completedWeight / totalWeight));
                }
            }

            if (totalWeight == 0) progress?.Report(1f);
        }
    }
}
