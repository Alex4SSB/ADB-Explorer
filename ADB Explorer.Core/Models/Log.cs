namespace ADB_Explorer.Models;

public class Log
{
    public string Content { get; set; }

    public DateTime TimeStamp { get; set; }

    public Log(string content, DateTime? timeStamp = null)
    {
        Content = content;
        TimeStamp = timeStamp is null ? DateTime.Now : timeStamp.Value;
    }

    public override string ToString()
    {
        return $"{TimeStamp:HH:mm:ss:fff} ⁞ {Content}";
    }

    private const char CONTROL_PICTURES = '\u2400';

    private const char DELETE_PICTURE = '\u2421';

    /// <summary>Swaps unprintable characters (separators etc.) for their Unicode pictures, which still copy out of the log.</summary>
    public static string Printable(string text) => string.Create(text.Length, text, (chars, source) =>
    {
        for (var i = 0; i < source.Length; i++)
        {
            chars[i] = source[i] switch
            {
                '\n' or '\r' or '\t' => source[i],
                < ' ' => (char)(CONTROL_PICTURES + source[i]),
                '\u007F' => DELETE_PICTURE,
                _ => source[i],
            };
        }
    });
}
