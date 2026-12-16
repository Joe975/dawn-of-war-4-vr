using System.Text.Json;
using System.Text.Json.Serialization;

namespace DawnOfWar4Vr.XrStereo;

// One file per recording. Rows are readable during play and survive the next launch.
internal sealed class InputTrace : IDisposable
{
    readonly StreamWriter writer;
    readonly JsonSerializerOptions json = new()
    {
        IncludeFields = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Converters = { new JsonStringEnumConverter() }
    };

    public string FileName { get; }
    public InputTrace(string folder, int build)
    {
        Directory.CreateDirectory(folder);
        FileName = Path.Combine(folder, $"hands-{DateTime.Now:yyyyMMdd-HHmmss-fffffff}-{Environment.ProcessId}.jsonl");
        writer = new StreamWriter(new FileStream(FileName, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
        try
        {
            writer.AutoFlush = true;
            Write(new { schema = 1, build, start = DateTimeOffset.Now, module = typeof(InputTrace).Module.ModuleVersionId });
        }
        catch { writer.Dispose(); throw; }
    }

    public void Write<T>(T row) => writer.WriteLine(JsonSerializer.Serialize(row, json));
    public void Dispose() => writer.Dispose();

    public static object Order(int id, string kind, bool active, bool known, float x, float mapY) =>
        new { id, kind, active, target = known ? new { x, z = -mapY } : null };
}
