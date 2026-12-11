using System.Windows;

namespace Reimbursement.Desktop.Services;

internal static class NativeImportDialog
{
    internal const string FileFilter="发票与压缩包 (*.pdf;*.zip;*.rar)|*.pdf;*.zip;*.rar|PDF 发票 (*.pdf)|*.pdf|ZIP / RAR 压缩包 (*.zip;*.rar)|*.zip;*.rar";
    // 无票页签：只收图片 + 压缩包（压缩包内图片由 worker 过滤），不收 PDF
    internal const string ImageFilter="截图与压缩包 (*.png;*.jpg;*.jpeg;*.bmp;*.webp;*.zip;*.rar)|*.png;*.jpg;*.jpeg;*.bmp;*.webp;*.zip;*.rar|图片 (*.png;*.jpg;*.jpeg;*.bmp;*.webp)|*.png;*.jpg;*.jpeg;*.bmp;*.webp|ZIP / RAR 压缩包 (*.zip;*.rar)|*.zip;*.rar";
    internal static string[] Select(Window owner,bool folders=false, bool finance=false, bool images=false)
    {
        if(folders)
        {
            var dialog=CreateFolderDialog();
            if(finance)dialog.Title="导入报销单文件夹（含子文件夹）";
            else if(images)dialog.Title="导入截图文件夹（含子文件夹）";
            return dialog.ShowDialog(owner)==true?dialog.FolderNames:[];
        }
        var files=CreateFileDialog();
        if(finance){files.Title="导入报销单";files.Filter="报销单与压缩包 (*.xlsx;*.zip;*.rar)|*.xlsx;*.zip;*.rar|Excel 报销单 (*.xlsx)|*.xlsx|ZIP / RAR 压缩包|*.zip;*.rar";}
        else if(images){files.Title="导入截图文件";files.Filter=ImageFilter;}
        return files.ShowDialog(owner)==true?files.FileNames:[];
    }
    internal static Microsoft.Win32.OpenFileDialog CreateFileDialog()=>new(){Title="导入发票文件",Filter=FileFilter,Multiselect=true,CheckFileExists=true,ValidateNames=true};
    internal static Microsoft.Win32.OpenFolderDialog CreateFolderDialog()=>new(){Title="导入发票文件夹（含子文件夹）",Multiselect=true};
}
