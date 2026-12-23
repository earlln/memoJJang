using System.Globalization;
using System.Windows;
using MemoJJang.Models;
using MemoJJang.Services;

namespace MemoJJang.Dialogs;

/// <summary>
/// 메뉴 여기저기에 흩어진 설정을 한곳에 모은 창.
/// 바뀐 값은 <see cref="Draft"/> 에만 담아 두고, 확인을 눌렀을 때 호출한 쪽이 한꺼번에 적용한다.
/// 그래서 취소하면 글꼴·페이지 설정처럼 하위 대화 상자에서 고른 값도 함께 버려진다.
/// </summary>
public partial class SettingsDialog : Window
{
    public SettingsDialog(AppSettings current, bool fileAssociationRegistered)
    {
        InitializeComponent();

        Draft = new AppSettings();
        Draft.CopyPreferencesFrom(current);
        FileAssociationCheck.IsChecked = fileAssociationRegistered;

        LoadFromDraft();
    }

    /// <summary>확인을 눌렀을 때의 설정 값. 설정 창이 다루는 항목만 의미가 있다.</summary>
    public AppSettings Draft { get; }

    /// <summary>연결 프로그램 목록에 등록된 상태로 두어야 하는지.</summary>
    public bool FileAssociationRegistered => FileAssociationCheck.IsChecked == true;

    private void LoadFromDraft()
    {
        ThemeLightRadio.IsChecked = Draft.Theme == AppTheme.Light;
        ThemeDarkRadio.IsChecked = Draft.Theme == AppTheme.Dark;
        ThemeSystemRadio.IsChecked = Draft.Theme == AppTheme.System;
        StatusBarCheck.IsChecked = Draft.ShowStatusBar;

        WordWrapCheck.IsChecked = Draft.WordWrap;

        CrLfRadio.IsChecked = Draft.DefaultLineEnding == LineEndingKind.CrLf;
        LfRadio.IsChecked = Draft.DefaultLineEnding == LineEndingKind.Lf;
        CrRadio.IsChecked = Draft.DefaultLineEnding == LineEndingKind.Cr;

        RestoreSessionCheck.IsChecked = Draft.RestoreSession;
        OpenLaunchedFileAloneCheck.IsChecked = Draft.OpenLaunchedFileAlone;
        OpenLaunchedFileAloneCheck.IsEnabled = Draft.RestoreSession;

        MarkdownAutoPreviewCheck.IsChecked = Draft.MarkdownPreviewAutoOpen;

        UpdateFontSummary();
        UpdateEncodingSummary();
        UpdatePageSummary();
    }

    /// <summary>체크 상자·칩처럼 화면에서 바로 고르는 값을 Draft 에 옮긴다.</summary>
    private void SaveToDraft()
    {
        Draft.Theme = ThemeLightRadio.IsChecked == true ? AppTheme.Light
            : ThemeDarkRadio.IsChecked == true ? AppTheme.Dark
            : AppTheme.System;
        Draft.ShowStatusBar = StatusBarCheck.IsChecked == true;

        Draft.WordWrap = WordWrapCheck.IsChecked == true;

        Draft.DefaultLineEnding = LfRadio.IsChecked == true ? LineEndingKind.Lf
            : CrRadio.IsChecked == true ? LineEndingKind.Cr
            : LineEndingKind.CrLf;

        Draft.RestoreSession = RestoreSessionCheck.IsChecked == true;
        Draft.OpenLaunchedFileAlone = OpenLaunchedFileAloneCheck.IsChecked == true;

        Draft.MarkdownPreviewAutoOpen = MarkdownAutoPreviewCheck.IsChecked == true;
    }

    private void UpdateFontSummary()
    {
        var family = Draft.FontFamily.Split(',')[0].Trim();
        var parts = new List<string> { family, $"{Draft.FontSize.ToString("0.#", CultureInfo.CurrentCulture)}pt" };

        if (Draft.FontBold)
        {
            parts.Add("굵게");
        }

        if (Draft.FontItalic)
        {
            parts.Add("기울임");
        }

        FontSummaryText.Text = string.Join(" · ", parts);
    }

    private void UpdateEncodingSummary()
    {
        EncodingSummaryText.Text = Draft.DefaultEncoding.DisplayName;
    }

    private void UpdatePageSummary()
    {
        static string Mm(double value) => value.ToString("0.#", CultureInfo.CurrentCulture);

        var orientation = Draft.PrintLandscape ? "가로" : "세로";
        PageSummaryText.Text =
            $"{orientation} · 여백 {Mm(Draft.PageMarginLeftMm)}/{Mm(Draft.PageMarginRightMm)}/" +
            $"{Mm(Draft.PageMarginTopMm)}/{Mm(Draft.PageMarginBottomMm)} mm";
        PageSummaryText.ToolTip = "왼쪽/오른쪽/위쪽/아래쪽 여백";
    }

    private void RestoreSession_Changed(object sender, RoutedEventArgs e)
    {
        // XAML 을 읽는 도중에 불려도 안전하도록 아래 체크 상자가 만들어졌는지 확인한다.
        if (OpenLaunchedFileAloneCheck is not null)
        {
            OpenLaunchedFileAloneCheck.IsEnabled = RestoreSessionCheck.IsChecked == true;
        }
    }

    private void ChangeFont_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new FontPickerDialog(Draft.FontFamily, Draft.FontSize, Draft.FontBold, Draft.FontItalic)
        {
            Owner = this
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        Draft.FontFamily = $"{dialog.SelectedFamily}, Malgun Gothic";
        Draft.FontSize = dialog.SelectedSize;
        Draft.FontBold = dialog.SelectedBold;
        Draft.FontItalic = dialog.SelectedItalic;
        UpdateFontSummary();
    }

    private void ChangeEncoding_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new EncodingPickerDialog(
            "새 문서의 기본 인코딩",
            "새 탭을 만들 때 사용할 인코딩을 고르세요. 이미 있는 파일은 열 때 인코딩을 자동으로 감지합니다.",
            Draft.DefaultEncoding,
            currentLineEnding: null)
        {
            Owner = this
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        Draft.DefaultEncodingId = dialog.SelectedEncoding.Id;
        UpdateEncodingSummary();
    }

    private void PageSetup_Click(object sender, RoutedEventArgs e)
    {
        // 페이지 설정 대화 상자는 받은 설정 개체에 바로 써 넣으므로 Draft 를 넘긴다.
        if (new PageSetupDialog(Draft) { Owner = this }.ShowDialog() == true)
        {
            UpdatePageSummary();
        }
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        Draft.CopyPreferencesFrom(new AppSettings());
        LoadFromDraft();
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        SaveToDraft();
        DialogResult = true;
    }
}
