using MESS.Common;
using MESS.Logging;
using MESS.Macros;
using MESS.Mapping;
using MLib.Mathematics.Spatial;
using MLib.Texturing;
using System.Globalization;
using System.Text;

namespace MESS.Formats.Obj
{
    /// <summary>
    /// OBJ is a file format that stores 3D geometry.
    /// It cannot store entity data, so it's only useful for exporting map geometry.
    /// </summary>
    public static class ObjFormat
    {
        public static void Export(Map map, Stream stream, string filePath, ObjFileSaveSettings? settings = null, ILogger? logger = null)
        {
            using (var objSaver = new ObjSaver(stream, filePath, settings, logger))
                objSaver.ExportMap(map);
        }


        class ObjSaver : IDisposable
        {
            public TextWriter Writer { get; }
            public string FilePath { get; }
            public ObjFileSaveSettings Settings { get; }
            public ILogger Logger { get; }

            private string TexturePathFormat { get; }
            private string ObjectNameFormat { get; }

            private string? SkipTexturesPattern { get; }
            private string FloatFormat { get; }
            private double Scale { get; }

            private Dictionary<string, TextureInfo> TextureDimensions = new();
            private Dictionary<Vector3D, int> Vertices = new();
            private Dictionary<Vector3D, int> Normals = new();
            private Dictionary<Vector2D, int> UvCoordinates = new();


            public ObjSaver(Stream stream, string filePath, ObjFileSaveSettings? settings, ILogger? logger)
            {
                Writer = new StreamWriter(stream, new UTF8Encoding(false));
                FilePath = filePath;
                Settings = settings ?? new ObjFileSaveSettings();
                Logger = logger ?? new MultiLogger();

                TexturePathFormat = Settings.TexturePathFormat ?? $"{{{Placeholders.TextureName}}}.png";
                ObjectNameFormat = Settings.ObjectNameFormat ?? GetDefaultObjectNameFormat(Settings.ObjectGrouping);

                if (Settings.SkipTextures.Any())
                    SkipTexturesPattern = Macros.Util.CreateWildcardNamesPattern(Settings.SkipTextures.Select(texture => texture.ToLowerInvariant()).ToArray());

                FloatFormat = "r";
                Scale = Settings.Scale <= 0 ? 1 : Settings.Scale;
            }

            public void Dispose()
            {
                Writer.Dispose();
            }

            public void ExportMap(Map map)
            {
                // Create the mtl file:
                if (Settings.MtlFilePath != "")
                    WriteMtlFile(map);


                // Prepare texture size information, for normalizing UV coordinates:
                if (map.Worldspawn.Properties.TryGetValue(Attributes.Wad, out var wadValue))
                    TextureDimensions = ReadTexturDimensions(wadValue);
                else
                    Logger.Warning("Map file contains no 'wad' property. UV coordinates will not be normalized.");


                // Prepare data (note that .obj file indices start at 1, not at 0):
                foreach (var brush in map.WorldGeometry.Concat(map.Entities.SelectMany(entity => entity.Brushes)))
                {
                    foreach (var face in brush.Faces)
                    {
                        if (SkipFace(face))
                            continue;

                        foreach (var vertex in face.Vertices)
                        {
                            if (!Vertices.ContainsKey(vertex))
                                Vertices[vertex] = Vertices.Count + 1;

                            var uv = GetNormalizedUVCoordinates(face, vertex);
                            if (!UvCoordinates.ContainsKey(uv))
                                UvCoordinates[uv] = UvCoordinates.Count + 1;
                        }

                        if (!Normals.ContainsKey(face.Plane.Normal))
                            Normals[face.Plane.Normal] = Normals.Count + 1;
                    }
                }


                // Write vertices, UV coordinates and normals:
                Writer.WriteLine();
                Writer.WriteLine("# Vertices");
                foreach (var kv in Vertices.OrderBy(kv => kv.Value))
                {
                    var vertex = ToTargetCoordinateSystem(kv.Key);
                    Writer.WriteLine($"v {FormatDouble(vertex.X * Scale)} {FormatDouble(vertex.Y * Scale)} {FormatDouble(vertex.Z * Scale)}");
                }

                Writer.WriteLine();
                Writer.WriteLine("# UV coordinates");
                foreach (var kv in UvCoordinates.OrderBy(kv => kv.Value))
                {
                    var uv = kv.Key;
                    Writer.WriteLine($"vt {FormatDouble(uv.X)} {FormatDouble(uv.Y)}");
                }

                Writer.WriteLine();
                Writer.WriteLine("# Normals");
                foreach (var kv in Normals.OrderBy(kv => kv.Value))
                {
                    var normal = ToTargetCoordinateSystem(kv.Key);
                    Writer.WriteLine($"vn {FormatDouble(kv.Key.X)} {FormatDouble(kv.Key.Y)} {FormatDouble(kv.Key.Z)}");
                }


                // Write objects and their faces:
                Writer.WriteLine();
                Writer.WriteLine("# Objects");
                switch (Settings.ObjectGrouping)
                {
                    case ObjObjectGrouping.Map:
                    {
                        Logger.Info("Creating a single object for the entire map.");

                        Writer.WriteLine();
                        WriteObjectName(entity: map.Worldspawn);
                        foreach (var brush in map.WorldGeometry.Concat(map.Entities.SelectMany(entity => entity.Brushes)))
                            WriteBrush(brush);
                        break;
                    }

                    case ObjObjectGrouping.Layer:
                    {
                        Logger.Info("Creating an object for each VIS-group/layer in the map.");

                        foreach (var visGroup in map.VisGroups)
                        {
                            // NOTE: In .jmf files, objects can be part of multiple VIS groups (layers).
                            //       To prevent duplicate geometry, we'll only take the first VIS group into account:
                            var brushes = GetBrushes(visGroup.Objects).Where(brush => brush.VisGroups.FirstOrDefault() == visGroup);
                            if (HasVisibleFaces(brushes))
                            {
                                Writer.WriteLine();
                                WriteObjectName(layer: visGroup);
                                foreach (var brush in brushes)
                                    WriteBrush(brush);
                            }
                        }

                        var ungroupedBrushes = map.WorldGeometry
                            .Where(brush => !brush.VisGroups.Any())
                            .Concat(map.Entities
                                .Where(entity => !entity.VisGroups.Any())
                                .SelectMany(entity => entity.Brushes));
                        if (HasVisibleFaces(ungroupedBrushes))
                        {
                            Writer.WriteLine();
                            Writer.WriteLine("o no_layer");
                            foreach (var brush in ungroupedBrushes)
                                WriteBrush(brush);
                        }
                        break;
                    }

                    case ObjObjectGrouping.Group:
                    {
                        Logger.Info("Creating an object for each group in the map.");

                        foreach (var group in map.Groups.Where(group => group.Group is null))
                        {
                            var brushes = GetBrushes(group.Objects);
                            if (HasVisibleFaces(brushes))
                            {
                                Writer.WriteLine();
                                WriteObjectName(group: group);
                                foreach (var brush in GetBrushes(group.Objects))
                                    WriteBrush(brush);
                            }
                        }

                        var ungroupedBrushes = map.WorldGeometry
                            .Where(brush => brush.Group is null)
                            .Concat(map.Entities
                                .Where(entity => entity.Group is null)
                                .SelectMany(entity => entity.Brushes))
                            .ToArray();
                        if (HasVisibleFaces(ungroupedBrushes))
                        {
                            Writer.WriteLine();
                            Writer.WriteLine("o no_group");
                            foreach (var brush in ungroupedBrushes)
                                WriteBrush(brush);
                        }
                        break;
                    }

                    case ObjObjectGrouping.Entity:
                    {
                        Logger.Info("Creating an object for each entity in the map.");

                        var entityID = 0;
                        foreach (var entity in map.Entities.Prepend(map.Worldspawn))
                        {
                            if (HasVisibleFaces(entity.Brushes))
                            {
                                Writer.WriteLine();
                                WriteObjectName(entity: entity, entityID: entityID);
                                foreach (var brush in entity.Brushes)
                                    WriteBrush(brush);
                            }

                            entityID += 1;
                        }
                        break;
                    }

                    default:
                    case ObjObjectGrouping.Brush:
                    {
                        Logger.Info("Creating an object for each brush in the map.");

                        var entityID = 0;
                        foreach (var entity in map.Entities.Prepend(map.Worldspawn))
                        {
                            var brushID = 0;
                            foreach (var brush in entity.Brushes)
                            {
                                if (HasVisibleFaces(brush))
                                {
                                    Writer.WriteLine();
                                    WriteObjectName(entity: entity, entityID: entityID, brushID: brushID);
                                    WriteBrush(brush);
                                }
                                brushID += 1;
                            }

                            entityID += 1;
                        }
                        break;
                    }
                }
            }

            private void WriteMtlFile(Map map)
            {
                var mtlFilePath = Settings.MtlFilePath ?? Path.ChangeExtension(FilePath, ".mtl");
                if (!Path.IsPathRooted(mtlFilePath))
                    mtlFilePath = Path.Combine(Path.GetDirectoryName(FilePath) ?? "", mtlFilePath);

                var mtlDirectory = Path.GetDirectoryName(mtlFilePath);
                if (!string.IsNullOrEmpty(mtlDirectory))
                    Directory.CreateDirectory(mtlDirectory);

                Logger.Info($"Creating '{mtlFilePath}'.");

                using (var mtlFile = File.Create(mtlFilePath))
                using (var mtlWriter = new StreamWriter(mtlFile, new UTF8Encoding(false)))
                {
                    var textureNames = map.WorldGeometry
                        .Concat(map.Entities.SelectMany(entity => entity.Brushes))
                        .SelectMany(brush => brush.Faces)
                        .Select(face => face.TextureName)
                        .Distinct()
                        .Where(textureName => !SkipTexture(textureName))
                        .ToArray();

                    foreach (var textureName in textureNames)
                    {
                        mtlWriter.WriteLine();
                        mtlWriter.WriteLine($"newmtl {textureName}");

                        var texturePath = TexturePathFormat.Replace($"{{{Placeholders.TextureName}}}", textureName);
                        mtlWriter.WriteLine($"map_Kd {texturePath}");
                    }

                    Logger.Info($"Written {textureNames.Length} texture entries to '{mtlFilePath}'.");
                }

                var relativeMtlPath = Path.GetRelativePath(Path.GetDirectoryName(FilePath) ?? "", mtlFilePath);
                Writer.WriteLine($"mtllib {relativeMtlPath}");
            }

            private Dictionary<string, TextureInfo> ReadTexturDimensions(string wadPaths)
            {
                var textures = new Dictionary<string, TextureInfo>();
                foreach (var path in wadPaths.Split(';'))
                {
                    var resolved = false;
                    foreach (var wadPath in GetPossibleWadFilePaths(path.Trim()))
                    {
                        if (File.Exists(wadPath))
                        {
                            Logger.Info($"Reading texture information from '{wadPath}'.");
                            var wadFile = WadFile.Load(wadPath);
                            foreach (var textureInfo in wadFile.TextureInfos)
                                textures[textureInfo.Name.ToLowerInvariant()] = textureInfo;

                            resolved = true;
                            break;
                        }
                    }

                    if (!resolved)
                        Logger.Warning($"Failed to resolve '{path}'.");
                }
                return textures;


                IEnumerable<string> GetPossibleWadFilePaths(string path)
                {
                    if (Path.IsPathRooted(path))
                    {
                        yield return path;
                    }
                    else
                    {
                        foreach (var textureDirectory in Settings.TexturesDirectories)
                            yield return Path.Combine(textureDirectory, path);
                    }
                }
            }


            private Vector2D GetNormalizedUVCoordinates(Face face, Vector3D vertex)
            {
                var uv = face.GetTextureCoordinates(vertex);
                uv.Y = -uv.Y;

                if (TextureDimensions.TryGetValue(face.TextureName.ToLowerInvariant(), out var textureInfo))
                    return new Vector2D(uv.X / textureInfo.Width, uv.Y / textureInfo.Height);
                else
                    return uv;
            }

            private IEnumerable<Brush> GetBrushes(IEnumerable<MapObject> mapObjects)
            {
                foreach (var mapObject in mapObjects)
                {
                    switch (mapObject)
                    {
                        case Group group:
                            foreach (var brush in GetBrushes(group.Objects))
                                yield return brush;
                            break;

                        case Entity entity:
                            foreach (var brush in entity.Brushes)
                                yield return brush;
                            break;

                        case Brush brush:
                            yield return brush;
                            break;
                    }
                }
            }

            private bool HasVisibleFaces(Brush brush)
                => brush.Faces.Any(face => !SkipFace(face));

            private bool HasVisibleFaces(IEnumerable<Brush> brushes)
                => brushes.Any(HasVisibleFaces);

            private bool SkipFace(Face face)
                => SkipTexture(face.TextureName);

            private bool SkipTexture(string textureName)
                => SkipTexturesPattern != null && System.Text.RegularExpressions.Regex.IsMatch(textureName.ToLowerInvariant(), SkipTexturesPattern);

            private void WriteObjectName(VisGroup? layer = null, Group? group = null, Entity? entity = null, int? entityID = null, int? brushID = null)
            {
                var objectName = System.Text.RegularExpressions.Regex.Replace(ObjectNameFormat, @"\{([^\}]+)\}", match =>
                {
                    var placeholder = match.Groups[1].Value;
                    switch (placeholder)
                    {
                        case Placeholders.LayerName: return layer?.Name ?? "";
                        case Placeholders.LayerId: return layer?.ID.ToString() ?? "";
                        case Placeholders.GroupId: return group?.ID.ToString() ?? "";
                        case Placeholders.EntityId: return entityID?.ToString() ?? "";
                        case Placeholders.BrushId: return brushID?.ToString() ?? "";
                    }

                    if (placeholder.StartsWith(Placeholders.EntityPropertyPrefix))
                    {
                        if (entity is null)
                            return "";

                        var key = placeholder.Substring(Placeholders.EntityPropertyPrefix.Length);
                        return entity.Properties.TryGetValue(key, out var value) ? value : "";
                    }

                    return match.Value;
                });

                // TODO: Does the .obj file format impose any restrictions on object names? I'm going to assume spaces can cause trouble:
                objectName = objectName.Replace(" ", "_");

                Writer.WriteLine($"o {objectName}");
            }

            private void WriteBrush(Brush brush)
            {
                foreach (var face in brush.Faces)
                {
                    if (SkipFace(face))
                        continue;

                    Writer.WriteLine($"usemtl {face.TextureName}");
                    Writer.Write($"f");
                    foreach (var vertex in face.Vertices)
                    {
                        var vertexID = Vertices[vertex];
                        var uvID = UvCoordinates[GetNormalizedUVCoordinates(face, vertex)];
                        var normalID = Normals[face.Plane.Normal];
                        Writer.Write($" {vertexID}/{uvID}/{normalID}");
                    }
                    Writer.WriteLine();
                }
            }


            private string GetDefaultObjectNameFormat(ObjObjectGrouping grouping)
            {
                switch (grouping)
                {
                    case ObjObjectGrouping.Map: return "map";
                    case ObjObjectGrouping.Layer: return $"layer_{{{Placeholders.LayerName}}}";
                    case ObjObjectGrouping.Group: return $"group_{{{Placeholders.GroupId}}}";
                    case ObjObjectGrouping.Entity: return $"entity_{{{Placeholders.EntityId}}}";

                    default:
                    case ObjObjectGrouping.Brush: return $"entity_{{{Placeholders.EntityId}}}_brush_{{{Placeholders.BrushId}}}";
                }
            }

            private Vector3D ToTargetCoordinateSystem(Vector3D point)
            {
                // Both .obj and .map files are right-handed, but .map files are z-up, while .obj files are y-up:
                var upY = Settings.UpAxis == ObjUpAxis.Y;

                return new Vector3D(
                    point.X,
                    upY ? point.Z : point.Y,
                    upY ? -point.Y : point.Z);
            }

            private string FormatDouble(double value)
                => value.ToString(FloatFormat, CultureInfo.InvariantCulture).Replace('E', 'e');
        }
    }
}
