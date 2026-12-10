using System.Globalization;
using System.Windows.Controls;
using System.Windows.Data;

namespace Reimbursement.Desktop.Converters;

/// <summary>
/// 行号转换器：返回数据项在 DataGrid 中从 1 开始的序号。
/// 绑定方式：MultiBinding 依次传入宿主 DataGrid 与当前行数据项，通过 Items.IndexOf 定位。
/// 过滤 / 搜索 / 排序后 ItemsSource 变化，序号会自动重排；仅可见行触发计算，性能可忽略。
/// </summary>
public sealed class RowIndexConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        // values[0] = 宿主 DataGrid，values[1] = 当前行绑定的数据项
        if (values.Length >= 2 && values[0] is DataGrid grid && values[1] is not null)
        {
            var index = grid.Items.IndexOf(values[1]);
            return index >= 0 ? (index + 1).ToString(culture) : string.Empty;
        }
        return string.Empty;
    }

    // 序号列只读，不需要回写
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
