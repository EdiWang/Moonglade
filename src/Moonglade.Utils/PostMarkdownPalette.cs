using System.Text;
using Markdig;
using Markdig.Extensions.CustomContainers;
using Markdig.Helpers;
using Markdig.Parsers;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax.Inlines;

namespace Moonglade.Utils;

internal sealed class PostMarkdownPalette : IMarkdownExtension
{
    private readonly record struct Color(string Light, string Dark);

    private static Color? Foreground(string name) => name switch
    {
        ".post-red" => new("#bd281e", "#ff8c80"),
        ".post-orange" => new("#a34b00", "#ffb36b"),
        ".post-gold" => new("#785b00", "#ffd36a"),
        ".post-green" => new("#157448", "#72dca7"),
        ".post-blue" => new("#245cb2", "#98bbff"),
        ".post-muted" => new("#59636b", "#b2bec7"),
        _ => null
    };

    private static Color? Background(string name) => name switch
    {
        ".post-highlight" => new("#fff1b8", "#44360e"),
        ".post-highlight-red" => new("#ffe2df", "#581f22"),
        _ => null
    };

    public void Setup(MarkdownPipelineBuilder pipeline)
    {
        pipeline.BlockParsers.TryRemove<CustomContainerParser>();
        pipeline.InlineParsers.Add(new PaletteParser());
    }

    public void Setup(MarkdownPipeline pipeline, IMarkdownRenderer renderer)
    {
        if (renderer is HtmlRenderer html)
            html.ObjectRenderers.Insert(0, new PaletteContainerRenderer());
    }

    private sealed class PaletteParser : InlineParser
    {
        public PaletteParser() => OpeningCharacters = ['{'];

        public override bool Match(InlineProcessor processor, ref StringSlice slice)
        {
            var target = processor.Inline;
            if (target is EmphasisDelimiterInline { DelimiterChar: ':', DelimiterCount: 2 } delimiter)
            {
                if (!delimiter.Type.HasFlag(DelimiterType.Close) || slice.PeekCharExtra(-1) != ':')
                    return false;
                var parent = delimiter.Parent;
                while (parent is DelimiterInline && parent is not EmphasisDelimiterInline { DelimiterChar: ':' })
                    parent = parent.Parent;
                if (parent is not EmphasisDelimiterInline { DelimiterCount: 2 } opener ||
                    !opener.Type.HasFlag(DelimiterType.Open))
                    return false;
            }
            else if (target is not LinkInline { IsImage: false } || slice.PeekCharExtra(-1) != ')')
            {
                return false;
            }

            var text = slice.Text.AsSpan(slice.Start, slice.Length);
            var end = text.IndexOf('}');
            if (end < 0 || !text[..end].StartsWith("{.post-", StringComparison.Ordinal))
                return false;

            Color? foreground = null;
            Color? background = null;
            foreach (var name in text[1..end].ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (Foreground(name) is { } fg && foreground is null)
                    foreground = fg;
                else if (Background(name) is { } bg && background is null)
                    background = bg;
                else
                    return false;
            }

            var attributes = target.GetAttributes();
            var style = new StringBuilder();
            if (foreground is { } ink)
            {
                attributes.AddClass("post-markdown-foreground");
                style.Append($"color:{ink.Light};--post-markdown-dark-color:{ink.Dark};");
            }
            if (background is { } fill)
            {
                attributes.AddClass("post-markdown-background");
                if (foreground is null)
                    style.Append("color:#212529;--post-markdown-dark-color:#f8f9fa;");
                style.Append($"background-color:{fill.Light};--post-markdown-dark-background:{fill.Dark};");
            }
            attributes.AddProperty("style", style.ToString());
            slice.Start += end + 1;
            return true;
        }
    }

    private sealed class PaletteContainerRenderer : HtmlCustomContainerInlineRenderer
    {
        protected override void Write(HtmlRenderer renderer, CustomContainerInline obj)
        {
            if (obj.TryGetAttributes() is not null)
            {
                base.Write(renderer, obj);
                return;
            }

            renderer.Write("::");
            renderer.WriteChildren(obj);
            renderer.Write("::");
        }
    }
}
