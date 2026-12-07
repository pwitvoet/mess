using MESS.Formats;
using MESS.Formats.JMF;
using MESS.Formats.MAP;
using MESS.Formats.Obj;
using MESS.Formats.RMF;
using MESS.Logging;
using MLib.Mathematics.Spatial;
using MScript.Parsing;

namespace MESS.Conversion
{
    class ConvertSettings
    {
        // Input:
        public DuplicateKeyHandling? DuplicateKeys { get; set; }
        public RmfSpawnflagsPropertyHandling? RmfSpawnflagProperty { get; set; }
        public TrenchbroomGroupHandling? TrenchBroomFuncGroup { get; set; }
        public InvalidBrushHandling? InvalidBrushHandling { get; set; }

        // Output:
        public ValueTooLongHandling? KeyValueTooLong { get; set; }
        public ValueTooLongHandling? TextureNameTooLong { get; set; }
        public InvalidCharacterHandling? InvalidKeyValue { get; set; }
        public string KeyValueReplacement { get; set; } = "'";
        public InvalidCharacterHandling? InvalidTextureName { get; set; }
        public string TextureNameReplacement { get; set; } = "_";
        public TooManyVisGroupsHandling? VisGroups { get; set; }
        public SplitOutput SplitOutput { get; set; }
        public SplitOrigin SplitOrigin { get; set; }

        // Jmf-specific:
        public JmfFileVersion? JmfVersion { get; set; }

        // Rmf-specific:
        public RmfFileVersion? RmfVersion { get; set; }

        // Map-specific:
        public int? MapDecimals { get; set; }
        public MapFileVariant? MapFormat { get; set; }
        public string? TrenchBroomGameName { get; set; }
        public string? MapWadProperty { get; set; }

        // Obj-specific:
        public string? ObjMtlFilePath { get; set; }
        public string? ObjTexturePathFormat { get; set; }
        public ObjObjectGrouping? ObjObjectGrouping { get; set; }
        public string? ObjObjectNameFormat { get; set; }
        public List<string> TextureDirectories { get; set; } = new();
        public bool UseDefaultObjSkipTextures { get; set; } = true;
        public HashSet<string> ObjSkipTextures { get; set; } = new();
        public double? ObjScale { get; set; }
        public ObjUpAxis? ObjUpAxis { get; set; }

        // VIS group filtering:
        public string[]? OnlyVisGroups { get; set; }
        public string[]? NotVisGroups { get; set; }
        public bool OnlyVisGroupObjects { get; set; }
        public bool NoInvisibleVisGroups { get; set; }
        public bool NoVisibleVisGroups { get; set; }
        public bool NoOmittedLayers { get; set; }

        // Entity filtering:
        public string[]? OnlyEntityClassnames { get; set; }
        public Expression? OnlyEntityPredicate { get; set; }
        public string[]? NotEntityClassnames { get; set; }
        public Expression? NotEntityPredicate { get; set; }

        // Cordoning:
        public BoundingBox? CordonArea { get; set; }
        public bool UseJmfCordonArea { get; set; }
        public string? CordonEntity { get; set; }
        public bool KeepCordonEntity { get; set; }
        public string? CordonTexture { get; set; }
        public double? CordonPadding { get; set; }
        public double? CordonThickness { get; set; }

        // Other settings:
        public LogLevel? LogLevel { get; set; }
        public string? LogPath { get; set; }

        // Input/output file paths: = "";
        public string InputPath { get; set; } = "";
        public string OutputPath { get; set; } = "";
    }
}
