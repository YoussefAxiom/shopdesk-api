using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace ShopDesk.Api.Data;

/// <summary>
/// SQLite has no native date type and cannot ORDER BY a DateTimeOffset column.
/// Storing the UTC tick count keeps timestamps exact, sortable and comparable in SQL.
/// </summary>
public static class DateTimeOffsetConverters
{
    public static readonly ValueConverter<DateTimeOffset, long> UtcTicks =
        new(value => value.UtcTicks, ticks => new DateTimeOffset(ticks, TimeSpan.Zero));
}
