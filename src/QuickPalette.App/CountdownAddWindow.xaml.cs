namespace QuickPalette.App;

using System.Windows;
using System.Windows.Input;

/// <summary>添加倒计时对话框（风格与 AddAppWindow 一致）：名称 + 日期 + 每年重复</summary>
public partial class CountdownAddWindow : Window
{
    public string EventName { get; private set; } = string.Empty;

    public DateTime EventDate { get; private set; } = DateTime.Today.AddDays(30);

    public bool Yearly { get; private set; }

    public CountdownAddWindow()
    {
        InitializeComponent();
        DateBox.SelectedDate = DateTime.Today.AddDays(30);
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NameBox.Text) || DateBox.SelectedDate == null)
        {
            MessageBox.Show("请填写名称并选择日期。", "添加倒计时", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        EventName = NameBox.Text.Trim();
        EventDate = DateBox.SelectedDate.Value;
        Yearly = YearlyBox.IsChecked == true;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
