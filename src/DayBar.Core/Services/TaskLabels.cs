namespace DayBar.Services;

/// <summary>
/// 任务的纯文本标签：分类与优先级文案。
/// 不依赖任何 UI 框架，Core（业务层）与 UI 层共用同一份定义，
/// 避免同一个词在两处各写一份、日后改词漏改一处。
/// </summary>
public static class TaskLabels
{
    /// <summary>可选分类（每次返回新数组，调用方可以安全地持有与修改）。</summary>
    public static string[] Categories => new[] { "工作", "学习", "生活", "个人" };

    /// <summary>优先级文案：0 高 / 1 中 / 2 低。</summary>
    public static string PriorityLabel(int p) => p switch { 0 => "高", 1 => "中", _ => "低" };
}
