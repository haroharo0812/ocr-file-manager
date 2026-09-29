using Microsoft.Data.SqlClient;

namespace OcrFileManager.Core.Data;

/// <summary>DataReader から NULL 安全に値を取り出すための拡張。</summary>
internal static class SqlReaderExtensions
{
    public static string Str(this SqlDataReader r, string name)
    {
        int i = r.GetOrdinal(name);
        return r.IsDBNull(i) ? string.Empty : r.GetString(i).TrimEnd();
    }

    public static string? StrOrNull(this SqlDataReader r, string name)
    {
        int i = r.GetOrdinal(name);
        return r.IsDBNull(i) ? null : r.GetString(i).TrimEnd();
    }

    public static int Int(this SqlDataReader r, string name)
    {
        int i = r.GetOrdinal(name);
        return r.IsDBNull(i) ? 0 : Convert.ToInt32(r.GetValue(i));
    }

    public static int? IntOrNull(this SqlDataReader r, string name)
    {
        int i = r.GetOrdinal(name);
        return r.IsDBNull(i) ? null : Convert.ToInt32(r.GetValue(i));
    }

    public static long Long(this SqlDataReader r, string name)
    {
        int i = r.GetOrdinal(name);
        return r.IsDBNull(i) ? 0L : Convert.ToInt64(r.GetValue(i));
    }

    public static long? LongOrNull(this SqlDataReader r, string name)
    {
        int i = r.GetOrdinal(name);
        return r.IsDBNull(i) ? null : Convert.ToInt64(r.GetValue(i));
    }

    public static double? DoubleOrNull(this SqlDataReader r, string name)
    {
        int i = r.GetOrdinal(name);
        return r.IsDBNull(i) ? null : Convert.ToDouble(r.GetValue(i));
    }

    public static bool Bool(this SqlDataReader r, string name)
    {
        int i = r.GetOrdinal(name);
        return !r.IsDBNull(i) && r.GetBoolean(i);
    }

    public static DateTime Date(this SqlDataReader r, string name)
    {
        int i = r.GetOrdinal(name);
        return r.IsDBNull(i) ? default : r.GetDateTime(i);
    }

    public static DateTime? DateOrNull(this SqlDataReader r, string name)
    {
        int i = r.GetOrdinal(name);
        return r.IsDBNull(i) ? null : r.GetDateTime(i);
    }

    public static byte Byte(this SqlDataReader r, string name)
    {
        int i = r.GetOrdinal(name);
        return r.IsDBNull(i) ? (byte)0 : Convert.ToByte(r.GetValue(i));
    }

    /// <summary>null を DBNull へ置き換える。</summary>
    public static object OrDbNull(this object? value) => value ?? DBNull.Value;
}
