using System.Globalization;
using System.Text;
using UniHop.Models;
namespace UniHop.Services;
public static class EarningsReportPdf
{
    public static byte[] Create(string title,FinanceReportVm report)
    {
        string Safe(string s)=>new string(s.Select(c=>c is >= ' ' and <= '~'?c:'?').ToArray()).Replace("\\","\\\\").Replace("(","\\(").Replace(")","\\)");
        string Money(decimal n)=>n.ToString("0.00",CultureInfo.InvariantCulture);
        var lines=new List<string>{"UniHop | Driver Earnings Report",title,$"Period: {report.Period.Start:dd MMM yyyy} - {report.Period.End:dd MMM yyyy} (MYT)","Method: "+report.Method,"Generated: "+FinancePeriod.Local(DateTime.UtcNow).ToString("dd MMM yyyy HH:mm"),"",$"Gross fare: RM {Money(report.Gross)}",$"Commission: RM {Money(report.Commission)}",$"Driver share: RM {Money(report.Net)}",$"Paid completed trips: {report.Rows.Count}",$"Average share: RM {Money(report.Average)}","","Payment | Booking | Method | Gross | Commission | Share | MYT date"};
        lines.AddRange(report.Rows.Select(r=>$"P-{r.PaymentId} | B-{r.BookingId} | {r.Method} | {Money(r.Gross)} | {Money(r.Commission)} | {Money(r.Net)} | {FinancePeriod.Local(r.RecordedAt):dd MMM yyyy}"));
        lines.AddRange(new[]{"","Recorded UniHop earnings, not proof of bank settlement.","Legacy payments without confirmation time use the recorded date."});
        var wrapped=lines.SelectMany(l=>l.Length==0?(IEnumerable<string>)new[]{""}:Enumerable.Range(0,(l.Length+84)/85).Select(i=>l.Substring(i*85,Math.Min(85,l.Length-i*85)))).ToList();
        var pages=wrapped.Chunk(40).ToArray();var objects=new List<string>{"<< /Type /Catalog /Pages 2 0 R >>","", "<< /Type /Font /Subtype /Type1 /BaseFont /Courier >>"};var ids=new List<int>();
        for(int i=0;i<pages.Length;i++){
            int pageId=objects.Count+1;ids.Add(pageId);var stream=new StringBuilder("BT /F1 10 Tf 14 TL 42 790 Td\n");
            foreach(var line in pages[i])stream.Append($"({Safe(line)}) Tj T*\n");stream.Append($"T* (Page {i+1} of {pages.Length}) Tj ET\n");var content=stream.ToString();
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >> >> /Contents {pageId+1} 0 R >>");objects.Add($"<< /Length {Encoding.ASCII.GetByteCount(content)} >>\nstream\n{content}endstream");}
        objects[1]=$"<< /Type /Pages /Count {ids.Count} /Kids [{string.Join(" ",ids.Select(id=>$"{id} 0 R"))}] >>";
        using var output=new MemoryStream();void Write(string s)=>output.Write(Encoding.ASCII.GetBytes(s));Write("%PDF-1.4\n");var offsets=new List<long>{0};
        for(int i=0;i<objects.Count;i++){offsets.Add(output.Position);Write($"{i+1} 0 obj\n{objects[i]}\nendobj\n");}var xref=output.Position;Write($"xref\n0 {offsets.Count}\n0000000000 65535 f \n");foreach(var offset in offsets.Skip(1))Write(offset.ToString("D10",CultureInfo.InvariantCulture)+" 00000 n \n");Write($"trailer\n<< /Size {offsets.Count} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");return output.ToArray();
    }
}
