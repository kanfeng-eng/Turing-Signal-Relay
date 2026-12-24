using UnityEngine;
using UnityEngine.UI;
using System.Text;
using System.Collections;
using System; // 导入此命名空间以便使用协程

public class DebugUIManager : MonoBehaviour
{
    // 请在 Inspector 中拖拽对应的 UI 元素到这些字段
    [Header("Police Side")]
    public Text policeDebugText;
    public ScrollRect policeScrollRect;

    [Header("Crime Side")]
    public Text crimeDebugText;
    public ScrollRect crimeScrollRect;

    public int maxLines = 30; // 限制显示的最大行数，防止性能问题

    // 单例模式，方便其他脚本访问
    public static DebugUIManager Instance { get; private set; }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
        }
        else
        {
            Instance = this;
            // 可选：如果希望 UI 在加载场景时不被销毁
            // DontDestroyOnLoad(gameObject);
        }
    }

    public void CrimeDebugDouble(double d)
    {
        // CrimeAI 对应 isPolice = false
        AppendDebugMessage(d.ToString(), false);
    }

    /// <summary>
    /// 供 CrimeAI 调用的调试字符串函数
    /// </summary>
    public void CrimeDebugString(string s)
    {
        // CrimeAI 对应 isPolice = false
        AppendDebugMessage(s, false);
    }

    // 为了匹配您原有的签名，这里提供了 PoliceAI 侧的 Debug 方法
    // 假设 PoliceAI 脚本也会有类似的 DebugDouble 和 DebugString 方法

    /// <summary>
    /// 供 PoliceAI 调用的调试双精度浮点数函数 (如 time)
    /// </summary>
    public void PoliceDebugDouble(double d)
    {
        // PoliceAI 对应 isPolice = true
        AppendDebugMessage(d.ToString(), true);
    }

    /// <summary>
    /// 供 PoliceAI 调用的调试字符串函数
    /// </summary>
    public void PoliceDebugString(string s)
    {
        // PoliceAI 对应 isPolice = true
        AppendDebugMessage(s, true);
    }


    // =======================================================
    // 核心追加逻辑
    // =======================================================

    private void AppendDebugMessage(string message, bool isPolice)
    {
        Text debugText = isPolice ? policeDebugText : crimeDebugText;
        ScrollRect scrollRect = isPolice ? policeScrollRect : crimeScrollRect;

        if (debugText == null || scrollRect == null)
        {
            // 如果 UI 组件未设置，至少输出到 Unity Console
            Debug.LogError($"Debug UI component missing for {(isPolice ? "Police" : "Crime")}. Message: {message}");
            return;
        }

        // ****** 关键修改点：使用 Time.time 格式化为两位小数 ******
        string timePrefix = TimeSpan.FromSeconds(Time.time).ToString(@"mm\:ss\:ff");
        string newLine = $"[{timePrefix}] {message}\n";

        debugText.text += newLine;

        // 1. 限制行数 (防止文本过多导致性能下降)
        LimitLines(debugText.text, maxLines);

        // 2. 滚动到底部 (使用协程确保布局更新完成后再滚动)
        StartCoroutine(ScrollToBottomNextFrame(debugText.rectTransform, scrollRect));
    }

    // 限制行数的核心逻辑
    private string LimitLines(string text, int limit)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        // 确保文本最后没有多余的空行，避免 lines.Length 被错误计算
        string trimmedText = text.TrimEnd('\n');

        string[] lines = trimmedText.Split('\n');

        // 检查是否需要限制行数
        if (lines.Length <= limit)
        {
            // 如果行数未超过限制，则返回原字符串
            return text;
        }

        // 如果超过限制
        StringBuilder sb = new StringBuilder();
        // 从 (lines.Length - limit) 开始遍历，以保留最新行
        for (int i = lines.Length - limit; i < lines.Length; i++)
        {
            // 确保不会添加空行（尽管 Split 应该处理了大部分）
            if (!string.IsNullOrEmpty(lines[i]))
            {
                sb.Append(lines[i]).Append('\n');
            }
        }
        return sb.ToString();
    }

    // 协程：等待布局更新完成后，强制滚动到底部
    private IEnumerator ScrollToBottomNextFrame(RectTransform contentTransform, ScrollRect scrollRect)
    {
        // 强制 Text 自身的布局元素更新
        LayoutRebuilder.ForceRebuildLayoutImmediate(contentTransform);

        // 强制 Content 容器根据子对象（Text）的新高度重算尺寸
        // Text 的父对象就是 Content
        if (contentTransform.parent != null)
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(contentTransform.parent as RectTransform);
        }

        // 等待一个帧，确保所有布局计算完成
        yield return null;

        // 滚动到底部 (0f 是底部)
        scrollRect.verticalNormalizedPosition = 0f;
    }
}