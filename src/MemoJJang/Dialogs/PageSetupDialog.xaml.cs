using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using MemoJJang.Services;

namespace MemoJJang.Dialogs;

/// <summary>인쇄 방향·여백·머리글·바닥글을 고르는 대화 상자. 확인하면 설정에 바로 반영한다.</summary>
public partial class PageSetupDialog : Window
{
    private const double MaxMarginMm = 100;

    private readonly AppSettings _settings;

    public PageSetupDialog(AppSettings settings)
    {
        InitializeComponent();

        _settings = settings;

        PortraitRadio.IsChecked = !settings.PrintLandscape;
        LandscapeRadio.IsChecked = settings.PrintLandscape;
        LeftBox.Text = FormatMm(settings.PageMarginLeftMm);
        RightBox.Text = FormatMm(settings.PageMarginRightMm);
        TopBox.Text = FormatMm(settings.PageMarginTopMm);
        BottomBox.Text = FormatMm(settings.PageMarginBottomMm);
        HeaderBox.Text = settings.PageHeader;
        FooterBox.Text = settings.PageFooter;
    }

    private static string FormatMm(double value) => value.ToString("0.#", CultureInfo.CurrentCulture);

    private bool TryReadMm(TextBox box, string name, out double value)
    {
        var text = box.Text.Trim();
        if ((double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) ||
             double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) &&
            value >= 0 && value <= MaxMarginMm)
        {
            return true;
        }

        ErrorText.Text = $"{name} 여백은 0 ~ {MaxMarginMm:0} 사이의 숫자로 입력하세요.";
        ErrorText.Visibility = Visibility.Visible;
        box.SelectAll();
        box.Focus();
        return false;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (!TryReadMm(LeftBox, "왼쪽", out var left) ||
            !TryReadMm(RightBox, "오른쪽", out var right) ||
            !TryReadMm(TopBox, "위쪽", out var top) ||
            !TryReadMm(BottomBox, "아래쪽", out var bottom))
        {
            return;
        }

        _settings.PrintLandscape = LandscapeRadio.IsChecked == true;
        _settings.PageMarginLeftMm = left;
        _settings.PageMarginRightMm = right;
        _settings.PageMarginTopMm = top;
        _settings.PageMarginBottomMm = bottom;
        _settings.PageHeader = HeaderBox.Text;
        _settings.PageFooter = FooterBox.Text;

        DialogResult = true;
    }
}
