using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace AchievementHelper.Controls;

/// <summary>
/// Attached property that renders Markdown (**bold**, *italic*, `code`, headings, and bullet/numbered lists)
/// into one <see cref="SelectableTextBlock"/>, so the user can select and copy the whole guide.
/// </summary>
public static partial class MarkdownRenderer
{
    public static readonly AttachedProperty<string?> MarkdownTextProperty =
        AvaloniaProperty.RegisterAttached<SelectableTextBlock, string?>("MarkdownText", typeof(MarkdownRenderer));

    private static readonly FontFamily CodeFont = new("Consolas, DejaVu Sans Mono, Liberation Mono, monospace");
    private static readonly IBrush TextBrush = new SolidColorBrush(Color.FromRgb(229, 229, 229));
    private static readonly IBrush ItalicBrush = new SolidColorBrush(Color.FromRgb(212, 212, 212));
    private static readonly IBrush CodeBackground = new SolidColorBrush(Color.FromRgb(38, 38, 38));
    private static readonly IBrush CodeBrush = new SolidColorBrush(Color.FromRgb(147, 197, 253));

    static MarkdownRenderer()
    {
        MarkdownTextProperty.Changed.AddClassHandler<SelectableTextBlock>((block, e) =>
        {
            block.ClearSelection();
            block.FontSize = 13.5;
            block.LineSpacing = 3;
            block.Foreground = TextBrush;
            block.Inlines = BuildInlines(e.NewValue as string ?? string.Empty);
        });
    }

    public static string? GetMarkdownText(SelectableTextBlock block) => block.GetValue(MarkdownTextProperty);
    public static void SetMarkdownText(SelectableTextBlock block, string? value) => block.SetValue(MarkdownTextProperty, value);

    [GeneratedRegex(@"^(?<indent>\s*)(?:[-*•]|\d+\.)\s+(?<text>.+)$")]
    private static partial Regex ListItemRegex();

    [GeneratedRegex(@"^(?<hashes>#{1,3})\s+(?<text>.+)$")]
    private static partial Regex HeadingRegex();

    [GeneratedRegex(@"(\*\*[^*]+\*\*|\*[^*]+\*|`[^`]+`)")]
    private static partial Regex InlineTokenRegex();

    public static InlineCollection BuildInlines(string markdown)
    {
        var inlines = new InlineCollection();
        int listNumber = 0; // 0 outside a list, -1 in a bullet list, otherwise the last number used.

        // Items of the same list go on consecutive lines; everything else gets a blank line before it.
        void StartBlock(bool nextListItem = false)
        {
            if (inlines.Count == 0)
                return;
            inlines.Add(new LineBreak());
            if (!nextListItem)
                inlines.Add(new LineBreak());
        }

        foreach (var rawLine in markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = rawLine.TrimEnd();
            if (line.Length == 0)
            {
                listNumber = 0;
                continue;
            }

            var headingMatch = HeadingRegex().Match(line);
            if (headingMatch.Success)
            {
                StartBlock();
                listNumber = 0;
                int level = headingMatch.Groups["hashes"].Value.Length;
                var heading = new Span
                {
                    FontWeight = FontWeight.Bold,
                    FontSize = level == 1 ? 16 : (level == 2 ? 15 : 14),
                    Foreground = Brushes.White
                };
                AppendInlineRuns(heading.Inlines, headingMatch.Groups["text"].Value.Trim());
                inlines.Add(heading);
                continue;
            }

            var listMatch = ListItemRegex().Match(line);
            if (listMatch.Success)
            {
                StartBlock(nextListItem: listNumber != 0);
                if (listNumber == 0)
                    listNumber = char.IsDigit(line.TrimStart()[0]) ? 1 : -1;
                else if (listNumber > 0)
                    listNumber++;

                inlines.Add(new Run(listNumber > 0 ? $"  {listNumber}. " : "  •  "));
                AppendInlineRuns(inlines, listMatch.Groups["text"].Value.Trim());
                continue;
            }

            StartBlock();
            listNumber = 0;
            AppendInlineRuns(inlines, line.Trim());
        }

        return inlines;
    }

    public static List<(string Kind, string Text)> TokenizeInline(string text)
    {
        var tokens = new List<(string Kind, string Text)>();
        if (string.IsNullOrEmpty(text))
            return tokens;

        int lastIndex = 0;
        foreach (Match m in InlineTokenRegex().Matches(text))
        {
            if (m.Index > lastIndex)
                tokens.Add(("text", text[lastIndex..m.Index]));

            var val = m.Value;
            if (val.StartsWith("**", StringComparison.Ordinal) && val.EndsWith("**", StringComparison.Ordinal) && val.Length > 4)
                tokens.Add(("bold", val[2..^2]));
            else if (val.StartsWith('*') && val.EndsWith('*') && val.Length > 2)
                tokens.Add(("italic", val[1..^1]));
            else if (val.StartsWith('`') && val.EndsWith('`') && val.Length > 2)
                tokens.Add(("code", val[1..^1]));
            else
                tokens.Add(("text", val));

            lastIndex = m.Index + m.Length;
        }

        if (lastIndex < text.Length)
            tokens.Add(("text", text[lastIndex..]));

        return tokens;
    }

    private static void AppendInlineRuns(InlineCollection inlines, string text)
    {
        foreach (var (kind, value) in TokenizeInline(text))
        {
            inlines.Add(kind switch
            {
                "bold" => new Run(value) { FontWeight = FontWeight.Bold, Foreground = Brushes.White },
                "italic" => new Run(value) { FontStyle = FontStyle.Italic, Foreground = ItalicBrush },
                "code" => new Run($" {value} ")
                {
                    FontFamily = CodeFont,
                    FontSize = 12.5,
                    Background = CodeBackground,
                    Foreground = CodeBrush
                },
                _ => new Run(value)
            });
        }
    }
}
