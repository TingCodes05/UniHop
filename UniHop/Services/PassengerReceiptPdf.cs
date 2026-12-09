using System.Globalization;
using System.Text;
using UniHop.Models;
namespace UniHop.Services;

// Minimal dependency-free, one-page PDF using the standard Helvetica font.
// Browser Print / Save PDF remains available for names/addresses outside this font's repertoire.
public static class PassengerReceiptPdf
{
    public static byte[] Create(PassengerPaymentRow row)
    {
        if(!row.Paid)throw new InvalidOperationException("Only confirmed payments have a receipt.");
        string Safe(string value) => new string(value.Normalize(NormalizationForm.FormD).Where(c=>CharUnicodeInfo.GetUnicodeCategory(c)!=UnicodeCategory.NonSpacingMark).Select(c=>c is >= ' ' and <= '~'?c:c is '\r' or '\n' or '\t'?' ':'?').ToArray());
        string Escape(string value)=>Safe(value).Replace("\\","\\\\").Replace("(","\\(").Replace(")","\\)");
        var content=new StringBuilder();
        void Text(string value,int x,int y,int size=11,bool bold=false,string color="0.19 0.16 0.18")
            => content.Append($"BT /{(bold?"F2":"F1")} {size} Tf {color} rg 1 0 0 1 {x} {y} Tm ({Escape(value)}) Tj ET\n");
        void Line(int y)=>content.Append($"0.89 0.84 0.87 RG 0.8 w 48 {y} m 547 {y} l S\n");
        int cursor=650;
        void Field(string label,string value)
        {
            Text(label,48,cursor,10,true);var safe=Safe(value);if(string.IsNullOrWhiteSpace(safe))safe="Not available";
            // Fixed length wrapping; 36 characters at 10pt is safe even for wide glyphs.
            for(int i=0;i<safe.Length;i+=36){Text(safe.Substring(i,Math.Min(36,safe.Length-i)),190,cursor,10);cursor-=15;}
            cursor-=8;
        }
        Text("UniHop",48,787,24,true,"0.65 0.29 0.48");Text("CARPOOL / SHARE / SAVE",48,767,9);Line(752);
        Text("Payment receipt",48,718,22,true);Text("PAYMENT CONFIRMED",48,695,10,true,"0.15 0.38 0.27");
        Text("RM "+row.Amount.ToString("N2",CultureInfo.InvariantCulture),48,669,23,true,"0.65 0.29 0.48");
        Field("Receipt no.",row.PaymentNumber);Field("Booking no.",$"B-{row.BookingId}");Field("Passenger",row.Passenger);Field("Driver",row.Driver);
        Field("Vehicle",row.Vehicle+" / "+row.Plate);Field("Payment method",row.Method);Field("Payment status",row.Status);Field("Recorded (MYT)",FinancePeriod.Local(row.RecordedAt).ToString("dd MMM yyyy HH:mm",CultureInfo.InvariantCulture));
        if(row.ConfirmedAt.HasValue)Field("Confirmed (MYT)",row.ConfirmedLabel);
        Field("Pickup",PassengerRideCentre.English(row.Pickup));Field("Destination",PassengerRideCentre.English(row.Destination));
        Line(cursor-4);Text("Confirmed within UniHop. Not a bank-issued receipt or validated LHDN e-Invoice.",48,cursor-22,9);
        Text("For original non-Latin names or addresses, print the online receipt.",48,cursor-36,9);
        Text("Thank you for riding with UniHop.",48,cursor-60,11,true,"0.65 0.29 0.48");
        var stream=content.ToString();
        var objects=new[]{"<< /Type /Catalog /Pages 2 0 R >>","<< /Type /Pages /Kids [3 0 R] /Count 1 >>","<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 4 0 R /F2 5 0 R >> >> /Contents 6 0 R >>","<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>","<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold >>",$"<< /Length {Encoding.ASCII.GetByteCount(stream)} >>\nstream\n{stream}endstream"};
        using var output=new MemoryStream();void Write(string s)=>output.Write(Encoding.ASCII.GetBytes(s));
        Write("%PDF-1.4\n");var offsets=new List<long>{0};
        for(int i=0;i<objects.Length;i++){offsets.Add(output.Position);Write($"{i+1} 0 obj\n{objects[i]}\nendobj\n");}
        var xref=output.Position;Write($"xref\n0 {offsets.Count}\n0000000000 65535 f \n");
        foreach(var offset in offsets.Skip(1))Write(offset.ToString("D10",CultureInfo.InvariantCulture)+" 00000 n \n");
        Write($"trailer\n<< /Size {offsets.Count} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");return output.ToArray();
    }
}
