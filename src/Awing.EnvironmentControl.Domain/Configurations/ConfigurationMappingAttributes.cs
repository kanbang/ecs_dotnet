namespace Awing.EnvironmentControl.Domain.Configurations;

/// <summary>
/// 标记配置属性在外部存储中的字段名。
/// Domain 只表达“业务字段对应哪个原始字段”，真正的映射动作由基础设施层解释这个特性后完成。
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ConfigFieldAttribute : Attribute
{
    /// <summary>
    /// 创建一个字段映射标记。
    /// </summary>
    public ConfigFieldAttribute(string name)
    {
        Name = name;
    }

    /// <summary>
    /// 外部配置源中的字段名。
    /// </summary>
    public string Name { get; }
}

/// <summary>
/// 标记某个属性不参与外部配置映射。
/// 常用于派生属性、兼容属性或仅供运行时消费的计算属性。
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ConfigIgnoreAttribute : Attribute
{
}
