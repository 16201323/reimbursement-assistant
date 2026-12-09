using System.Windows;

namespace Reimbursement.Desktop.Services;

internal static class NativeImportDialog
{
    internal const string FileFilter="发票与压缩包 (*.pdf;*.zip;*.rar)|*.pdf;*.zip;*.rar|PDF 发票 (*.pdf)|*.pdf|ZIP / RAR 压缩包 (*.zip;*.rar)|*.zip;*.rar";
    internal static string[] Select(Window owner,bool folders=false, bool finance=false)
    {
        if(folders)
        {
            var dialog=CreateFolderDialog();if(finance)dialog.Title="导入报销单文件夹（含子文件夹）";return dialog.ShowDialog(owner)==true?dialog.FolderNames:[];
        }
        var files=CreateFileDialog();
        if(finance){files.Title="导入报销单";files.Filter="报销单与压缩包 (*.xlsx;*.zip;*.rar)|*.xlsx;*.zip;*.rar|Excel 报销单 (*.xlsx)|*.xlsx|ZIP / RAR 压缩包|*.zip;*.rar";}
        return files.ShowDialog(owner)==true?files.FileNames:[];
    }
    internal static Microsoft.Win32.OpenFileDialog CreateFileDialog()=>new(){Title="导入发票文件",Filter=FileFilter,Multiselect=true,CheckFileExists=true,ValidateNames=true};
    internal static Microsoft.Win32.OpenFolderDialog CreateFolderDialog()=>new(){Title="导入发票文件夹（含子文件夹）",Multiselect=true};
}
