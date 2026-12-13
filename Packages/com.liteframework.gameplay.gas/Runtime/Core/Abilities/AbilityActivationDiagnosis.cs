namespace LiteFramework.Gameplay.Gas.Core
{
    /// <summary>记录一次手动激活预检的状态。阻塞标签由查询的缓冲区返回。</summary>
    public readonly struct AbilityActivationDiagnosis
    {
        internal AbilityActivationDiagnosis(bool isActive, bool isEnding, bool isOnCooldown, float remainingCooldown,
            bool isMissingRequiredTags, bool isBlockedByTags, bool isBlockedByActiveAbility, bool canActivateEvaluated,
            bool isRejectedByCanActivate, bool isCooldownEffectBlocked, bool isCostBlocked)
        {
            IsActive = isActive;
            IsEnding = isEnding;
            IsOnCooldown = isOnCooldown;
            RemainingCooldown = remainingCooldown;
            IsMissingRequiredTags = isMissingRequiredTags;
            IsBlockedByTags = isBlockedByTags;
            IsBlockedByActiveAbility = isBlockedByActiveAbility;
            CanActivateEvaluated = canActivateEvaluated;
            IsRejectedByCanActivate = isRejectedByCanActivate;
            IsCooldownEffectBlocked = isCooldownEffectBlocked;
            IsCostBlocked = isCostBlocked;
        }

        public bool IsReady => CanActivateEvaluated && !IsRejectedByCanActivate && !IsCooldownEffectBlocked && !IsCostBlocked;
        public bool IsActive { get; }
        public bool IsEnding { get; }
        public bool IsOnCooldown { get; }
        /// <summary>匹配冷却标签的持续效果中最长的剩余时间。仅有外部标签且无对应计时器时为零。</summary>
        public float RemainingCooldown { get; }
        public bool IsMissingRequiredTags { get; }
        public bool IsBlockedByTags { get; }
        public bool IsBlockedByActiveAbility { get; }
        public bool CanActivateEvaluated { get; }
        public bool IsRejectedByCanActivate { get; }
        public bool IsCooldownEffectBlocked { get; }
        public bool IsCostBlocked { get; }
    }
}
