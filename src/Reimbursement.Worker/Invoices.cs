using System.IO.Compression;
using System.Security.Cryptography;

internal record InputPdf(string Path, string Origin, string Sha256);
internal record ImportError(string Origin,string Error);
internal static class Invoices
{
    public static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    public static (List<InputPdf>,List<ImportError>) Discover(string source,string output)
    {
        Directory.CreateDirectory(output); var found=new List<InputPdf>();var errors=new List<ImportError>();
        // The queue avoids recursion-stack overflow. Internal paths are never used as extraction paths.
        var queue=new Queue<(string Origin,byte[] Bytes)>();
        foreach(var file in Directory.EnumerateFiles(source,"*",SearchOption.AllDirectories).OrderBy(x=>x,StringComparer.Ordinal))
        {
            try{queue.Enqueue((Path.GetRelativePath(source,file),File.ReadAllBytes(file)));}
            catch(Exception ex){errors.Add(new(file,ex.Message));}
        }
        while(queue.TryDequeue(out var entry))
        {
            try
            {
                var ext=Path.GetExtension(entry.Origin).ToLowerInvariant();
                if(ext==".zip")
                {
                    using var zip=new ZipArchive(new MemoryStream(entry.Bytes),ZipArchiveMode.Read);
                    foreach(var item in zip.Entries.Where(x=>x.Name.Length>0).OrderBy(x=>x.FullName,StringComparer.Ordinal))
                    {
                        using var stream=item.Open();using var memory=new MemoryStream();stream.CopyTo(memory);
                        queue.Enqueue((entry.Origin+" → "+item.FullName,memory.ToArray()));
                    }
                }
                else if(ext==".pdf")
                {
                    var path=Path.Combine(output,$"invoice_{found.Count+1:0000}.pdf");File.WriteAllBytes(path,entry.Bytes);
                    found.Add(new(path,entry.Origin,Hash(entry.Bytes)));
                }
                // OFD is outside the agreed PDF scope; record discovery separately in report.
            }
            catch(Exception ex){errors.Add(new(entry.Origin,ex.GetType().Name+": "+ex.Message));}
        }
        return(found,errors);
    }
    public static Invoice Parse(InputPdf input) => RecognitionInvoices.Parse(input);
}
