using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace MemoJJang.Services;

/// <summary>
/// 메모장의 머리글/바닥글 코드를 해석한다.
/// &amp;f 파일 이름, &amp;p 쪽 번호, &amp;d 날짜, &amp;t 시간, &amp;&amp; 문자 '&amp;',
/// &amp;l/&amp;c/&amp;r 은 그 뒤의 글자를 왼쪽/가운데/오른쪽에 둔다(지정이 없으면 가운데).
/// </summary>
public static class PageCodeFormatter
{
    public readonly record struct Parts(string Left, string Center, string Right);

    public static Parts Format(string template, string fileName, int pageNumber, DateTime now)
    {
        var left = new StringBuilder();
        var center = new StringBuilder();
        var right = new StringBuilder();
        var current = center;

        for (var i = 0; i < template.Length; i++)
        {
            var ch = template[i];

            if (ch != '&' || i + 1 >= template.Length)
            {
                current.Append(ch);
                continue;
            }

            var code = char.ToLowerInvariant(template[++i]);
            switch (code)
            {
                case 'f':
                    current.Append(fileName);
                    break;
                case 'p':
                    current.Append(pageNumber.ToString(CultureInfo.CurrentCulture));
                    break;
                case 'd':
                    current.Append(now.ToString("d", CultureInfo.CurrentCulture));
                    break;
                case 't':
                    current.Append(now.ToString("t", CultureInfo.CurrentCulture));
                    break;
                case 'l':
                    current = left;
                    break;
                case 'c':
                    current = center;
                    break;
                case 'r':
                    current = right;
                    break;
                case '&':
                    current.Append('&');
                    break;
                default:
                    // 알 수 없는 코드는 그대로 찍는다.
                    current.Append('&').Append(template[i]);
                    break;
            }
        }

        return new Parts(left.ToString(), center.ToString(), right.ToString());
    }
}

/// <summary>
/// FlowDocument 의 쪽을 그대로 쓰면서 각 쪽의 위·아래 여백에 머리글과 바닥글을 그려 넣는다.
/// </summary>
public sealed class HeaderFooterPaginator : DocumentPaginator
{
    private readonly DocumentPaginator _inner;
    private readonly Thickness _margin;
    private readonly string _header;
    private readonly string _footer;
    private readonly string _fileName;
    private readonly Typeface _typeface;
    private readonly double _fontSize;
    private readonly DateTime _printedAt = DateTime.Now;

    public HeaderFooterPaginator(DocumentPaginator inner, Thickness margin, string header, string footer,
                                 string fileName, Typeface typeface, double fontSize)
    {
        _inner = inner;
        _margin = margin;
        _header = header;
        _footer = footer;
        _fileName = fileName;
        _typeface = typeface;
        _fontSize = fontSize;
    }

    public override DocumentPage GetPage(int pageNumber)
    {
        var page = _inner.GetPage(pageNumber);
        if (page == DocumentPage.Missing || page.Visual is null)
        {
            return page;
        }

        var size = page.Size;

        var root = new ContainerVisual();
        root.Children.Add(page.Visual);

        var overlay = new DrawingVisual();
        using (var dc = overlay.RenderOpen())
        {
            var number = pageNumber + 1;

            if (!string.IsNullOrWhiteSpace(_header))
            {
                var parts = PageCodeFormatter.Format(_header, _fileName, number, _printedAt);
                DrawBand(dc, parts, size, top: 0, height: _margin.Top);
            }

            if (!string.IsNullOrWhiteSpace(_footer))
            {
                var parts = PageCodeFormatter.Format(_footer, _fileName, number, _printedAt);
                DrawBand(dc, parts, size, top: size.Height - _margin.Bottom, height: _margin.Bottom);
            }
        }

        root.Children.Add(overlay);
        return new DocumentPage(root, size, page.BleedBox, page.ContentBox);
    }

    /// <summary>여백 띠(top~top+height)의 세로 가운데에 세 칸을 그린다.</summary>
    private void DrawBand(DrawingContext dc, PageCodeFormatter.Parts parts, Size size, double top, double height)
    {
        var width = Math.Max(0, size.Width - _margin.Left - _margin.Right);

        void Draw(string text, TextAlignment alignment)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            var formatted = new FormattedText(
                text,
                CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                _typeface,
                _fontSize,
                Brushes.Black,
                1.0)
            {
                MaxTextWidth = Math.Max(1, width),
                MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis,
                TextAlignment = alignment
            };

            var y = top + Math.Max(0, (height - formatted.Height) / 2);
            dc.DrawText(formatted, new Point(_margin.Left, y));
        }

        Draw(parts.Left, TextAlignment.Left);
        Draw(parts.Center, TextAlignment.Center);
        Draw(parts.Right, TextAlignment.Right);
    }

    public override void ComputePageCount() => _inner.ComputePageCount();

    public override bool IsPageCountValid => _inner.IsPageCountValid;

    public override int PageCount => _inner.PageCount;

    public override Size PageSize
    {
        get => _inner.PageSize;
        set => _inner.PageSize = value;
    }

    public override IDocumentPaginatorSource Source => _inner.Source;
}
