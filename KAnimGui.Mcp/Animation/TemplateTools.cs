using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using static KAnimStudio.AnimationTemplates;

namespace KAnimGui.Mcp.Animation;

internal sealed record AnimationTemplateSummary(string Name, string[] DefaultAnimations, int AnimationCount);
internal sealed record AnimationTemplateList(AnimationTemplateSummary[] Items);
internal sealed record AnimationTemplateMotion(string Id, string Label, int Frames, double Fps);
internal sealed record AnimationTemplatePage(string Template, int TotalMatches, int Offset,
    int Limit, AnimationTemplateMotion[] Items, int? NextOffset);

[McpServerToolType]
internal sealed class TemplateTools(AnimationSession session)
{
    [McpServerTool(Name = "list_animation_templates", ReadOnly = true, Destructive = false, UseStructuredContent = true)]
    [Description("列出 KAnim Studio 可用的动画模板、默认动作和动作数量。模板资源来自当前安装的 Studio。")]
    public AnimationTemplateList List()
    {
        return new(KAnimStudio.EditorScml.Templates.Keys.Select(template =>
            new AnimationTemplateSummary(template, Defaults[template], Menu[template].Length)).ToArray());
    }

    [McpServerTool(Name = "list_template_animations", ReadOnly = true, Destructive = false, UseStructuredContent = true)]
    [Description("分页列出指定模板的动作 ID、中文标签、帧数和帧率。返回的 Id 可传给 create_animation_project_from_template。")]
    public AnimationTemplatePage Motions(string template, string? query = null, int offset = 0, int limit = 50)
    {
        if (offset < 0 || limit is < 1 or > 100) throw new McpException("offset 必须非负，limit 必须在 1–100 之间。");
        if (!Menu.TryGetValue(template, out var ids)) throw new McpException("未知工程模板：" + template);
        var details = JsonSerializer.SerializeToElement(Details).GetProperty(template);
        var terms = (query ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var items = ids.Select(id =>
        {
            var detail = details.GetProperty(id);
            return new AnimationTemplateMotion(id, Labels.GetValueOrDefault(id, id),
                detail.GetProperty("frames").GetInt32(), detail.GetProperty("fps").GetDouble());
        }).Where(item => terms.All(term => item.Id.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            item.Label.Contains(term, StringComparison.OrdinalIgnoreCase))).ToArray();
        var page = items.Skip(offset).Take(limit).ToArray();
        return new(template, items.Length, offset, limit, page,
            offset + page.Length < items.Length ? offset + page.Length : null);
    }

    [McpServerTool(Name = "create_animation_project_from_template", UseStructuredContent = true)]
    [Description("用 Studio 模板创建动画工程。省略 animations 使用模板默认动作，传空数组 referenceOnly=true 可只导入模板图集作为参考素材。")]
    public AnimationStatus Create(string name, string template, string[]? animations = null,
        bool referenceOnly = false, bool live = false, bool replace = false) => session.Run(() =>
    {
        if (string.IsNullOrWhiteSpace(name)) throw new McpException("工程名称不能为空。");
        if (referenceOnly && animations is { Length: > 0 })
            throw new McpException("referenceOnly=true 时 animations 必须省略或传空数组。");
        var selected = referenceOnly ? Array.Empty<string>() : animations;
        var draft = KAnimStudio.AnimationTemplates.Create(name, template, selected);
        return session.Start(draft, live, replace);
    });
}
