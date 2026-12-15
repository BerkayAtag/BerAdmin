using System.Text.Json;
using System.Text.Json.Serialization;

namespace BerAdmin.Core;

public enum ListKind { Services, Processes, Applications, Sessions, SystemEvents, ApplicationEvents, ConfigMgr, BigFix, BitLocker, Updates, ScheduledTasks, ComputerPolicy }
public sealed record ListRow(string Name, string Detail, string Extra);
public sealed record ListPage(ListKind Kind, bool Truncated, ListRow[] Rows)
{
    public const int Limit = 100;
    private static readonly JsonSerializerOptions Options = new(JsonSerializerOptions.Strict)
    {
        Converters = { new JsonStringEnumConverter<ListKind>(allowIntegerValues: false) }
    };

    public static ListPage Parse(ListKind expected, string json)
    {
        ListPage? page;
        try { page = JsonSerializer.Deserialize<ListPage>(json, Options); }
        catch (JsonException e) { throw new FormatException("Invalid list JSON.", e); }
        if (page is null || page.Kind != expected || !Enum.IsDefined(expected) || page.Rows is null ||
            page.Rows.Length > Limit || page.Rows.Any(r => r is null || string.IsNullOrWhiteSpace(r.Name) ||
                r.Detail is null || r.Extra is null))
            throw new FormatException("Invalid list page.");
        return page;
    }
}

public interface IListProvider
{
    Task<ListPage> ReadListAsync(InventoryEndpoint endpoint, ListKind kind, CancellationToken cancellation);
}
