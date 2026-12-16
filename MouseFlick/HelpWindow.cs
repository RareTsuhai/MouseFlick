using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MouseFlick;

/// <summary>How to use MouseFlick, from the tray menu.</summary>
public sealed class HelpWindow : Window
{
    public HelpWindow()
    {
        Title = "MouseFlick 使い方";
        Width = 500;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Yu Gothic UI, Segoe UI");

        var panel = new StackPanel { Margin = new Thickness(24, 18, 24, 22) };

        void Heading(string text) => panel.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 16,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, panel.Children.Count == 0 ? 0 : 18, 0, 8),
        });

        // Term and description in aligned columns, like a tab stop.
        void Row(string term, string description)
        {
            var grid = new Grid { Margin = new Thickness(14, 0, 0, 4) };
            grid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(150),
            });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var termBlock = new TextBlock
            {
                Text = term,
                FontSize = 13,
                LineHeight = 20,
                FontWeight = FontWeights.SemiBold,
            };
            var descriptionBlock = new TextBlock
            {
                Text = description,
                FontSize = 13,
                LineHeight = 20,
                TextWrapping = TextWrapping.Wrap,
            };
            Grid.SetColumn(descriptionBlock, 1);
            grid.Children.Add(termBlock);
            grid.Children.Add(descriptionBlock);
            panel.Children.Add(grid);
        }

        Heading("起動");
        Row("左＋右クリック", "パッドを表示（設定で変更可）");
        Row("左＋右クリック", "パッドを閉じる（デフォルト）");
        Row("盤面", "閉じたときの盤面のまま次も開く");

        Heading("入力");
        Row("フリック", "キーを押して上下左右へ、離すと入力");
        Row("モードキー列", "タップ＝盤切り替え");
        Row("", "右フリック＝あいう⇄アイウ");
        Row("", "ABC⇄abc　☆123⇄Fキー");
        Row("", "（フリック方向は設定で変更可）");
        Row("削除キー", "左＝行頭まで削除　右＝DEL");
        Row("", "下＝閉じる　上＝設定");
        Row("空白キー", "左＝TAB　上＝コピー");
        Row("", "下＝貼り付け　右＝Undo");
        Row("エンターキー", "右端の外へフリック＝Shift+Enter");
        Row("", "左端を超えてフリック＝Ctrl+Enter");
        Row("a/A", "直前の英字の大小を切り替え");

        Heading("パッド表示中");
        Row("右クリック", "エンター");
        Row("ホイール回転", "カーソル移動（変換中は文節移動）");
        Row("右＋ホイール", "変換・候補選択");
        Row("ホイール押し", "半角／全角の切り替え");
        Row("右＋左クリック", "削除（長押しで連続）");

        Content = panel;
    }
}
