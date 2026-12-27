using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Xml;
using Microsoft.EntityFrameworkCore;

namespace Whitehatone.Endpoints;

public static class AccessExport
{
    public static readonly string[] Columns = ["Name","Code","Company","Active","CreatedAt"];
    public static string[] GridColumns(string page)=>page=="workforce" ?
        ["Name","Email","Company","Department","Designation","OfficeId","ShiftId","Code","Active"] :
        page=="companies" ? ["Name","Code","Description","Active","CreatedAt"] :
        page=="departments" ? ["Name","Company","Description","Active","CreatedAt"] :
        page=="company-policies" ? ["Name","Category","Company","EffectiveDate","Active"] :
        page=="modules" ? ["Name","Category","Description","Active","CreatedAt"] : Columns;
    public static async Task<byte[]> Render(IQueryable<AccessRecord> query,string format,string[] columns)
    {
        using var buffer = new MemoryStream();
        if (format=="xlsx")
        {
            using var zip = new ZipArchive(buffer,ZipArchiveMode.Create,true);
            void Part(string name,string contents)
            {
                using var writer=new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(contents);
            }
            Part("[Content_Types].xml","""<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/></Types>""");
            const string rel="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            void Relationship(string file,string type,string target) => Part(file,$"""<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="{rel}/{type}" Target="{target}"/></Relationships>""");
            Relationship("_rels/.rels","officeDocument","xl/workbook.xml");
            Relationship("xl/_rels/workbook.xml.rels","worksheet","worksheets/sheet1.xml");
            const string sheet="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            Part("xl/workbook.xml",$"""<workbook xmlns="{sheet}" xmlns:r="{rel}"><sheets><sheet name="Records" sheetId="1" r:id="rId1"/></sheets></workbook>""");
            using var stream=zip.CreateEntry("xl/worksheets/sheet1.xml").Open();
            using var xml=XmlWriter.Create(stream,new XmlWriterSettings{Encoding=new UTF8Encoding(false)});
            xml.WriteStartElement("worksheet",sheet);xml.WriteStartElement("sheetData",sheet);
            void Row(IEnumerable<string> values)
            {
                xml.WriteStartElement("row",sheet);
                foreach(var value in values)
                {
                    xml.WriteStartElement("c",sheet);xml.WriteAttributeString("t","inlineStr");
                    xml.WriteStartElement("is",sheet);xml.WriteElementString("t",sheet,value);
                    xml.WriteEndElement();xml.WriteEndElement();
                }
                xml.WriteEndElement();
            }
            Row(columns);
            await foreach(var row in query.AsAsyncEnumerable()) Row(Values(row,columns));
            xml.WriteEndElement();xml.WriteEndElement();
        }
        else
        {
            using var writer=new StreamWriter(buffer,Encoding.UTF8,leaveOpen:true);
            var print=format=="print";
            if(print) writer.Write("<!doctype html><html><head><meta charset=utf-8><title>Access records</title></head><body><table>");
            void Row(IEnumerable<string> values)
            {
                if(print) writer.WriteLine("<tr>"+string.Concat(values.Select(v=>"<td>"+HtmlEncoder.Default.Encode(v)+"</td>"))+"</tr>");
                else writer.WriteLine(string.Join(",",values.Select(CsvCell)));
            }
            Row(columns);
            await foreach(var row in query.AsAsyncEnumerable()) Row(Values(row,columns));
            if(print) writer.Write("</table></body></html>");
        }
        return buffer.ToArray();
    }
    private static IEnumerable<string> Values(AccessRecord r,string[] columns) =>
        columns.Select(c=>c switch {"Name"=>r.Name,"Code"=>r.Code??"","Company"=>r.Company,"Email"=>r.Email??"",
            "Department"=>r.Department??"","Designation"=>r.Designation??"","OfficeId"=>r.OfficeId?.ToString()??"",
            "ShiftId"=>r.ShiftId?.ToString()??"","Category"=>r.Category??"","Description"=>r.Description??"","CreatedAt"=>ListDate.Text(r.CreatedAt),"EffectiveDate"=>r.EffectiveDate?.ToString("yyyy-MM-dd")??"",_=>r.Active?"Yes":"No"});
    private static string CsvCell(string value)
    {
        if(value.TrimStart() is { Length: >0 } trimmed && "=+-@".Contains(trimmed[0])) value="'"+value;
        return "\""+value.Replace("\"","\"\"")+"\"";
    }
}
