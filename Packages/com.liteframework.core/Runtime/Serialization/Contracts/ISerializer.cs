
namespace LiteFramework.Core.Serialization
{
    /// <summary>
    /// 在对象与文本之间转换数据。
    /// </summary>
    public interface ITextSerializer
    {
        string Serialize<T>(T value);
        T Deserialize<T>(string text);
    }
    /// <summary>
    /// 在对象与字节数组之间转换数据。
    /// </summary>
    public interface IBinarySerializer
    {
        byte[] Serialize<T>(T value);
        T Deserialize<T>(byte[] bytes);
    }
}
