namespace LiteFramework.Input.Core.Contracts
{
    /// <summary>切换输入动作映射并读写改键覆盖。</summary>
    public interface IInputActionMapDriver
    {
        void SetActiveMap(string mapName);
        void DisableAll();
        string SaveBindingOverridesJson();
        void LoadBindingOverridesJson(string json);
        void ResetBindingOverrides();
    }
}
