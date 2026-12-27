using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace AchievementHelper.Controls;

/// <summary>
/// Attached property that renders Markdown (**bold**, *italic*, `code`, headings, and bullet/numbered lists)
/// into a read-only selectable WPF RichTextBox.
/// </summary>
public static partial class MarkdownRenderer
{
    public static readonly DependencyProperty MarkdownTextProperty =
        DependencyProperty.RegisterAttached(
            "MarkdownText",
            typeof(string),
            typeof(MarkdownRenderer),
            new PropertyMetadata(string.Empty, OnMarkdownTextChanged));

    public static string GetMarkdownText(DependencyObject obj) => (string)obj.GetValue(MarkdownTextProperty);
    public static void SetMarkdownText(DependencyObject obj, string value) => obj.SetValue(MarkdownTextProperty, value);

    [GeneratedRegex(@"^(?<indent>\s*)(?:[-*•]|\d+\.)\s+(?<text>.+)$")]
    private static partial Regex ListItemRegex();

    [GeneratedRegex(@"^(?<hashes>#{1,3})\s+(?<text>.+)$")]
    private static partial Regex HeadingRegex();

    [GeneratedRegex(@"(\*\*[^*]+\*\*|\*[^*]+\*|`[^`]+`)")]
    private static partial Regex InlineTokenRegex();

    private static void OnMarkdownTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not RichTextBox rtb)
            return;

        rtb.PreviewMouseWheel -= ForwardMouseWheelToParent;
        rtb.PreviewMouseWheel += ForwardMouseWheelToParent;

        var markdown = e.NewValue as string ?? string.Empty;
        rtb.Document = BuildFlowDocument(markdown);
    }

    private static void ForwardMouseWheelToParent(object sender, MouseWheelEventArgs e)
    {
        if (sender is not DependencyObject dep || e.Handled)
            return;

        e.Handled = true;
        var parent = VisualTreeHelper.GetParent(dep);
        while (parent is not null && parent is not ScrollViewer)
            parent = VisualTreeHelper.GetParent(parent);

        if (parent is UIElement target)
        {
            var args = new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
            {
                RoutedEvent = UIElement.MouseWheelEvent,
                Source = sender
            };
            target.RaiseEvent(args);
        }
    }

    public static FlowDocument BuildFlowDocument(string markdown)
    {
        var doc = new FlowDocument
        {
            PagePadding = new Thickness(0),
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 13.5,
            Foreground = new SolidColorBrush(Color.FromRgb(229, 229, 229))
        };

        if (string.IsNullOrWhiteSpace(markdown))
            return doc;

        var lines = markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        List? currentList = null;

        foreach (var rawLine in lines)
        {
            var line = rawLine.TrimEnd();
            if (string.IsNullOrWhiteSpace(line))
            {
                currentList = null;
                continue;
            }

            var headingMatch = HeadingRegex().Match(line);
            if (headingMatch.Success)
            {
                currentList = null;
                int level = headingMatch.Groups["hashes"].Value.Length;
                var p = new Paragraph
                {
                    Margin = new Thickness(0, doc.Blocks.Count == 0 ? 0 : 8, 0, 4),
                    FontWeight = FontWeights.Bold,
                    FontSize = level == 1 ? 16 : (level == 2 ? 15 : 14),
                    Foreground = Brushes.White,
                    LineHeight = 22
                };
                AppendInlineRuns(p.Inlines, headingMatch.Groups["text"].Value.Trim());
                doc.Blocks.Add(p);
                continue;
            }

            var listMatch = ListItemRegex().Match(line);
            if (listMatch.Success)
            {
                if (currentList is null)
                {
                    currentList = new List
                    {
                        MarkerStyle = line.TrimStart().Length > 0 && char.IsDigit(line.TrimStart()[0])
                            ? TextMarkerStyle.Decimal
                            : TextMarkerStyle.Disc,
                        MarkerOffset = 8,
                        Padding = new Thickness(18, 0, 0, 0),
                        Margin = new Thickness(0, 4, 0, 6)
                    };
                    doc.Blocks.Add(currentList);
                }

                var itemPara = new Paragraph
                {
                    Margin = new Thickness(0, 0, 0, 6),
                    LineHeight = 21
                };
                AppendInlineRuns(itemPara.Inlines, listMatch.Groups["text"].Value.Trim());
                currentList.ListItems.Add(new ListItem(itemPara));
                continue;
            }

            currentList = null;
            var para = new Paragraph
            {
                Margin = new Thickness(0, 0, 0, 8),
                LineHeight = 21
            };
            AppendInlineRuns(para.Inlines, line.Trim());
            doc.Blocks.Add(para);
        }

        return doc;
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
            switch (kind)
            {
                case "bold":
                    inlines.Add(new Bold(new Run(value)) { Foreground = Brushes.White });
                    break;
                case "italic":
                    inlines.Add(new Italic(new Run(value)) { Foreground = new SolidColorBrush(Color.FromRgb(212, 212, 212)) });
                    break;
                case "code":
                    inlines.Add(new Run($" {value} ")
                    {
                        FontFamily = new FontFamily("Consolas"),
                        FontSize = 12.5,
                        Background = new SolidColorBrush(Color.FromRgb(38, 38, 38)),
                        Foreground = new SolidColorBrush(Color.FromRgb(147, 197, 253))
                    });
                    break;
                default:
                    inlines.Add(new Run(value));
                    break;
            }
        }
    }
}
