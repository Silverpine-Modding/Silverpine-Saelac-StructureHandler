#nullable enable
using System;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Threading.Tasks;

namespace StructureHandler;

// Recovery files live outside the import glob. Only immutable history snapshots
// reach this worker; it never uses Unity, native serializers or the live model.
internal sealed class EditorRecovery
{
    private readonly object gate = new();
    private bool retired;
    internal readonly string Path;
    internal EditorRecovery(string path) => Path = path;
    private static DataContractJsonSerializer Serializer() => new(typeof(StructureFile),
        new DataContractJsonSerializerSettings { MaxItemsInObjectGraph = int.MaxValue });

    internal Task WriteAsync(StructureFile snapshot) => Task.Run(() =>
    {
        string temp = Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            {
                Serializer().WriteObject(stream, snapshot);
                stream.Flush(true);
            }
            lock (gate)
            {
                if (retired) return;
                if (File.Exists(Path)) File.Replace(temp, Path, null);
                else File.Move(temp, Path);
            }
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    });

    internal void Retire()
    {
        lock (gate)
        {
            retired = true;
            if (File.Exists(Path)) File.Delete(Path);
        }
    }

    internal static StructureFile Read(string path)
    {
        using var stream = File.OpenRead(path);
        if (Serializer().ReadObject(stream) is not StructureFile file || file.formatVersion != 3 ||
            file.objects == null || file.supportingTerrain == null)
            throw new InvalidDataException("Not a supported editor recovery document.");
        StructurePlacementPolicy.ValidateDocumentGeometry(file, repairMissingAnchor: true);
        file.occupiedPositions = new();
        file.planningTiles = PlanningTiles.Normalize(file.planningTiles);
        return file;
    }
}
