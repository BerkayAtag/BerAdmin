using System.Text.Json;
namespace BerAdmin.Core;

public sealed record InventoryResult(bool Ok,string Code,string Message,IReadOnlyList<Dictionary<string,string>> Rows)
{
    public static InventoryResult Error(string code,string message="")=>new(false,code,message,[]);
    public static InventoryResult Parse(string json)
    {
        try
        {
            using var doc=JsonDocument.Parse(json);
            var root=doc.RootElement;
            if(root.ValueKind!=JsonValueKind.Object || !root.TryGetProperty("ok",out var ok))return Error("invalid");
            if(ok.ValueKind==JsonValueKind.False)
                return Error(Read(root,"code","other"),Read(root,"message",""));
            if(ok.ValueKind!=JsonValueKind.True || !root.TryGetProperty("rows",out var rows) || rows.ValueKind!=JsonValueKind.Array)
                return Error("invalid");
            List<Dictionary<string,string>> list=[];
            foreach(var row in rows.EnumerateArray())
            {
                if(row.ValueKind!=JsonValueKind.Object)return Error("invalid");
                list.Add(row.EnumerateObject().ToDictionary(p=>p.Name,p=> p.Value.ValueKind==JsonValueKind.Null ? "" : p.Value.ToString()));
            }
            return new(true,"ok","",list);
        }
        catch(Exception e) when(e is JsonException or ArgumentException or InvalidOperationException){return Error("invalid");}
    }
    private static string Read(JsonElement element,string key,string fallback) =>
        element.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString()??fallback:fallback;
}
