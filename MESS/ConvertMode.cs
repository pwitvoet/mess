using MESS.Common;
using MESS.Formats;
using MESS.Formats.JMF;
using MESS.Formats.MAP;
using MESS.Formats.MAP.Trenchbroom;
using MESS.Formats.Obj;
using MESS.Formats.RMF;
using MESS.Geometry;
using MESS.Logging;
using MESS.Macros;
using MESS.Macros.Functions;
using MESS.Mapping;
using MESS.Util;
using MLib.Mathematics;
using MLib.Mathematics.Spatial;
using MScript;
using MScript.Evaluation;
using MScript.Parsing;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace MESS
{
    enum SplitOutput
    {
        /// <summary>
        /// Do not split the map into multiple output files.
        /// </summary>
        NoSplit,

        /// <summary>
        /// Create an output file for each layer (VIS group).
        /// </summary>
        Layer,

        /// <summary>
        /// Create an output file for each top-level group.
        /// </summary>
        Group,

        /// <summary>
        /// Create an output file for each entity.
        /// </summary>
        Entity,
    }

    enum SplitOrigin
    {
        /// <summary>
        /// Do not move the content.
        /// </summary>
        Global,

        /// <summary>
        /// Use the center of the content's bounding box as the origin.
        /// </summary>
        Center,

        /// <summary>
        /// Use the center-top of the content's bounding box as the origin.
        /// </summary>
        Top,

        /// <summary>
        /// Use the center-bottom of the content's bounding box as the origin.
        /// </summary>
        Bottom,

        /// <summary>
        /// Use the entity's origin brush as origin, if it has one.
        /// </summary>
        OriginBrush,

        /// <summary>
        /// Use the entity's origin as origin. This essentially sets the entity's origin to 0 0 0.
        /// </summary>
        Origin,
    }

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

    class ConvertMode
    {
        public static int Run(string[] args)
        {
            var stopwatch = Stopwatch.StartNew();

            var settings = new ConvertSettings();
            var commandLineParser = GetCommandLineParser(settings);

            try
            {
                // Special commands:
                if (args.Contains("-help"))
                {
                    ShowHelp(commandLineParser);
                    return 0;
                }

                commandLineParser.Parse(args.Where(arg => arg != "-convert").ToArray());

                var logPath = settings.LogPath ?? FileSystem.GetFullPath(string.IsNullOrEmpty(settings.InputPath) ? "mess-convert.log" : $"{settings.InputPath}.mess-convert.log");
                var logLevel = settings.LogLevel ?? LogLevel.Info;
                using (var logger = CreateLogger(logLevel, logPath))
                {
                    logger.Minimal($"MESS v{Program.MessVersion}: Macro Entity Scripting System");
                    logger.Minimal("----- CONVERT MODE -----");
                    logger.Minimal($"Command line: {Environment.CommandLine}");
                    logger.Minimal($"Arguments: {string.Join(" ", Environment.GetCommandLineArgs())}");
                    logger.Minimal("");

                    try
                    {
                        // Load input map:
                        Map map;
                        try
                        {
                            logger.Info($"Loading '{settings.InputPath}'.");

                            var fileLoadSettings = CreateFileLoadSettings(settings);
                            map = MapFile.Load(settings.InputPath, fileLoadSettings, logger);
                        }
                        catch (Exception ex)
                        {
                            logger.Error($"Failed to load '{settings.InputPath}'.", ex);
                            var innerException = ex.InnerException;
                            while (innerException != null)
                            {
                                logger.Error("Inner exception:", innerException);
                                innerException = innerException.InnerException;
                            }
                            return -1;
                        }


                        // Filtering:
                        ApplyVisGroupFiltering(map, settings, logger);
                        ApplyEntityFiltering(map, settings, logger, out var excludeWorldspawn);

                        // Cordon area:
                        ApplyCordonSettings(map, settings, logger);

                        // Wad property:
                        if (!string.IsNullOrEmpty(settings.MapWadProperty))
                            map.Properties[Attributes.Wad] = settings.MapWadProperty;


                        // Save output map(s):
                        var outputExtension = Path.GetFileNameWithoutExtension(settings.OutputPath);
                        var outputFilePaths = new Dictionary<string, int>();

                        foreach ((var outputMap, var outputPath) in SplitMap(map, settings.SplitOutput, excludeWorldspawn, Path.GetFileNameWithoutExtension(settings.InputPath), settings.OutputPath))
                        {
                            ApplySplitOrigin(outputMap, settings.SplitOutput, settings.SplitOrigin);

                            // Ensure that each output map has a unique filename:
                            var outputFilePath = outputPath;
                            var count = 0;
                            if (outputFilePaths.TryGetValue(outputFilePath, out count))
                                outputFilePath = Path.Combine(Path.GetDirectoryName(outputFilePath) ?? "", $"{Path.GetFileNameWithoutExtension(outputFilePath)} ({count}){Path.GetExtension(outputFilePath)}");
                            outputFilePaths[outputFilePath] = count + 1;

                            try
                            {
                                logger.Info($"Saving to '{outputFilePath}'.");

                                var fileSaveSettings = CreateFileSaveSettings(settings);
                                MapFile.Save(outputMap, outputFilePath, fileSaveSettings, logger);

                                logger.Info($"Map saved. Map contains {outputMap.WorldGeometry.Count} brushes and {outputMap.Entities.Count} entities.");
                            }
                            catch (Exception ex)
                            {
                                logger.Error($"Failed to save '{outputFilePath}'.", ex);
                                var innerException = ex.InnerException;
                                while (innerException != null)
                                {
                                    logger.Error("Inner exception:", innerException);
                                    innerException = innerException.InnerException;
                                }
                            }
                        }
                    }
                    finally
                    {
                        logger.Minimal("");
                        logger.Minimal($"Finished in {stopwatch.ElapsedMilliseconds / 1000f:0.##} seconds.");
                        logger.Minimal("");
                        logger.Minimal("----- END MESS -----");
                    }
                }
            }
            catch (Exception ex)
            {
                var noLogFile = settings.LogLevel == LogLevel.Off;
                using (var errorLogger = CreateLogger(LogLevel.Error, noLogFile ? null : FileSystem.GetFullPath("mess-convert.log")))
                    errorLogger.Error($"A problem has occurred: {ex.GetType().Name}: '{ex.Message}'.");

                ShowHelp(commandLineParser);
                return -1;
            }

            return 0;
        }

        /// <summary>
        /// Returns a command-line parser that will fill the given settings object when it parses command-line arguments.
        /// </summary>
        private static CommandLine GetCommandLineParser(ConvertSettings settings)
        {
            return new CommandLine()
                // Input-related options:
                .Section("Input:")
                .Option(
                    "-duplicatekeys",
                    s => settings.DuplicateKeys = ParseOption<DuplicateKeyHandling>(s),
                    $"How to handle duplicate keys in the input file. Valid options are: {GetOptions<DuplicateKeyHandling>()}. Default behavior is {ToString(DuplicateKeyHandling.UseFirst)}.")
                .Option(
                    "-rmfspawnflagproperty",
                    s => settings.RmfSpawnflagProperty = ParseOption<RmfSpawnflagsPropertyHandling>(s),
                    $"Decides whether 'spawnflags' properties in .rmf files should be ignored (Hammer) or used (J.A.C.K.). Valid options are: {GetOptions<RmfSpawnflagsPropertyHandling>()}. Default behavior is {ToString(RmfSpawnflagsPropertyHandling.Use)}.")
                .Option(
                    "-tbfuncgroup",
                    s => settings.TrenchBroomFuncGroup = ParseOption<TrenchbroomGroupHandling>(s),
                    $"Decides whether func_group entities in TrenchBroom .map files should be read as groups and VIS groups, or left as entities. Valid options are: {GetOptions<TrenchbroomGroupHandling>()}. Default behavior is {ToString(TrenchbroomGroupHandling.ConvertToGroup)}.")
                .Option(
                    "-invalidbrush",
                    s => settings.InvalidBrushHandling = ParseOption<InvalidBrushHandling>(s),
                    $"How to deal with invalid brushes. Valid options are: {GetOptions<InvalidBrushHandling>()}. Default value is {ToString(InvalidBrushHandling.Fail)}.")

                // Output-related options:
                .Section("Output:")
                .Option(
                    "-keyvaluetoolong",
                    s => settings.KeyValueTooLong = ParseOption<ValueTooLongHandling>(s),
                    $"How to handle keys or values that are too long for the output format. Valid options are: {GetOptions<ValueTooLongHandling>()}. Default behavior is {ToString(ValueTooLongHandling.Fail)}.")
                .Option(
                    "-texturenametoolong",
                    s => settings.TextureNameTooLong = ParseOption<ValueTooLongHandling>(s),
                    $"How to handle texture names that are too long for the output format. Valid options are: {GetOptions<ValueTooLongHandling>()}. Default behavior is {ToString(ValueTooLongHandling.Fail)}.")
                .Option(
                    "-invalidkeyvalue",
                    s => settings.InvalidKeyValue = ParseOption<InvalidCharacterHandling>(s),
                    $"How to handle keys or values that contain invalid characters (double quotes). Valid options are: {GetOptions<InvalidCharacterHandling>()}. Default behavior is {ToString(InvalidCharacterHandling.Replace)}.")
                .Option(
                    "-keyvaluereplacement",
                    s => settings.KeyValueReplacement = s,
                    "The replacement for invalid characters in keys or values. Default value is ' (single quote).")
                .Option(
                    "-invalidtexturename",
                    s => settings.InvalidTextureName = ParseOption<InvalidCharacterHandling>(s),
                    $"How to handle texture names that contain invalid characters (spaces). Valid options are: {GetOptions<InvalidCharacterHandling>()}. Default behavior is {ToString(InvalidCharacterHandling.Replace)}.")
                .Option(
                    "-texturenamereplacement",
                    s => settings.TextureNameReplacement = s,
                    "The replacement for invalid characters in texture names. Default value is _ (underscore).")
                .Option(
                    "-visgroups",
                    s => settings.VisGroups = ParseOption<TooManyVisGroupsHandling>(s),
                    $"How to handle VIS group assignment if an object is part of multiple VIS groups, but the output format only supports one. Valid options are: {GetOptions<TooManyVisGroupsHandling>()}. Default behavior is {ToString(TooManyVisGroupsHandling.UseFirst)}.")
                .Option(
                    "-split",
                    s => settings.SplitOutput = ParseOption<SplitOutput>(s),
                    $"How to split the input map into multiple output files. Valid options are: {GetOptions<SplitOutput>()}. Default behavior is {ToString(SplitOutput.NoSplit)}, which converts the entire map to a single output file." +
                    $"The following placeholders can be used in the output file path: {{{Placeholders.MapName}}}, {{{Placeholders.LayerName}}}, {{{Placeholders.LayerId}}}, {{{Placeholders.GroupId}}}, {{{Placeholders.EntityId}}} and {{{Placeholders.EntityPropertyPrefix}.<property>}}, depending on the chosen split mode.")
                .Option(
                    "-splitorigin",
                    s => settings.SplitOrigin = ParseOption<SplitOrigin>(s),
                    $"How to reposition the content of each output file, when using -split. Valid options are: {GetOptions<SplitOrigin>()}. Default behavior is {ToString(SplitOrigin.Global)}, which leaves content at its original position.")

                // Jmf output:
                .Section("Jmf format output:")
                .Option(
                    "-jmfversion",
                    s => settings.JmfVersion = ParseOption<JmfFileVersion>(s),
                    $"The output .jmf file version. Valid options are: {GetOptions<JmfFileVersion>()}. Default version is {ToString(JmfFileVersion.V122)}.")

                // Rmf output:
                .Section("Rmf format output:")
                .Option(
                    "-rmfversion",
                    s => settings.RmfVersion = ParseOption<RmfFileVersion>(s),
                    $"The output .rmf file version. Valid options are: {GetOptions<RmfFileVersion>()}. Default version is {ToString(RmfFileVersion.V2_2)}.")

                // Map output:
                .Section("Map format output:")
                .Option(
                    "-mapdecimals",
                    s => settings.MapDecimals = Math.Max(0, int.Parse(s)),
                    "The precision of numbers in the output .map file. Should be a positive number. When omitted, the default roundtrip format is used, which may use scientific notation.")
                .Option(
                    "-mapformat",
                    s => settings.MapFormat = ParseOption<MapFileVariant>(s),
                    $"The output .map format. Valid options are: {GetOptions<MapFileVariant>()}. Default format is {ToString(MapFileVariant.Valve220)}.")
                .Option(
                    "-tbgame",
                    s => settings.TrenchBroomGameName = s,
                    "The game name in the output .map file (TrenchBroom format).")
                .Option(
                    "-wad",
                    s => settings.MapWadProperty = s,
                    "This sets the special 'wad' map property in the output .map file.")

                // Obj output:
                .Section("Obj format output:")
                .Option(
                    "-mtlfilepath",
                    s => settings.ObjMtlFilePath = s,
                    "The location of the associated .mtl file. By default, it will have the same name as the .obj file.")
                .Option(
                    "-mtltexturepathformat",
                    s => settings.ObjTexturePathFormat = s,
                    "The map_Kd path format. Use {texturename} as placeholder. The default format is \"{texturename}.png\".")
                .Option(
                    "-objectgrouping",
                    s => settings.ObjObjectGrouping = ParseOption<ObjObjectGrouping>(s),
                    $"How to divide the map content into objects. Valid options are: {GetOptions<ObjObjectGrouping>()}. Default is {ToString(ObjObjectGrouping.Brush)}.")
                .Option(
                    "-objectnameformat",
                    s => settings.ObjObjectNameFormat = s,
                    $"The name format for object names. Available placeholders are {{{Placeholders.LayerName}}}, {{{Placeholders.LayerId}}}, {{{Placeholders.GroupId}}}, {{{Placeholders.EntityId}}}, {{{Placeholders.BrushId}}} and {{{Placeholders.EntityPropertyPrefix}.<property>}}. The default format depends on the object grouping mode.")
                .Option(
                    "-texturedirs",
                    s => settings.TextureDirectories.AddRange(s.Split(';').Select(dir => dir.Trim())),
                    "A semicolon-separated list of directories that contain the map's .wad files. This is used to resolve relative wad paths, and is needed for normalizing UV coordinates. If the input file does not contain wad information, use the -wad option to specify a list of wad files. Directories are tried in the specified order. The input map's directory is tried as fallback.")
                .Option(
                    "-objskiptextures",
                    s =>
                    {
                        settings.UseDefaultObjSkipTextures = false;
                        foreach (var textureName in ParseCommaSeparatedList(s))
                            settings.ObjSkipTextures.Add(textureName.Trim());
                    },
                    "A comma-separated list of texture names. Faces with these textures will be excluded in the output .obj file. By default, 'null' and 'skip' textures are skipped. Texture names may include wildcards (*).")
                .Option(
                    "-objscale",
                    s => settings.ObjScale = ParseDoubleOrFraction(s),
                    "All geometry will be scaled by this factor. Default is 1.")
                .Option(
                    "-objupaxis",
                    s => settings.ObjUpAxis = ParseOption<ObjUpAxis>(s),
                    $"Which axis is the up-axis. Valid options are: {GetOptions<ObjUpAxis>()}. The default is {ToString(ObjUpAxis.Y)}.")

                // VIS group filtering:
                .Section("VIS group filtering:")
                .Option(
                    "-onlyvisgroups",
                    s => settings.OnlyVisGroups = ParseCommaSeparatedList(s),
                    "Only objects that belong to one of the listed VIS groups are included in the output map. VIS group names may include wildcards (*). Multiple VIS group names must be separated by commas.")
                .Option(
                    "-notvisgroups",
                    s => settings.NotVisGroups = ParseCommaSeparatedList(s),
                    "Objects that belong to one of the listed VIS groups are excluded from the output map. VIS group names may include wildcards (*). Multiple VIS group names must be separated by commas.")
                .Switch(
                    "-onlyvisgroupobjects",
                    () => settings.OnlyVisGroupObjects = true,
                    "Objects that do not belong to any VIS group are excluded from the output map.")
                .Switch(
                    "-noinvisiblevisgroups",
                    () => settings.NoInvisibleVisGroups = true,
                    "Objects that belong to an invisible VIS group are excluded from the output map.")
                .Switch(
                    "-novisiblevisgroups",
                    () => settings.NoVisibleVisGroups = true,
                    "Objects that belong to a visible VIS group are excluded from the output map.")
                .Switch(
                    "-noomittedlayers",
                    () => settings.NoOmittedLayers = true,
                    "Objects that belong to a TrenchBroom layer that is set to be omitted from export are excluded from the output map.")

                // Entity filtering:
                .Section("Entity filtering:")
                .Option(
                    "-onlyentities",
                    s =>
                    {
                        settings.OnlyEntityPredicate = Parser.ParseSingleExpression(s);
                        if (settings.OnlyEntityPredicate == null)
                            settings.OnlyEntityClassnames = ParseCommaSeparatedList(s);
                    },
                    "Only entities that match this filter will be included in the output map. The filter can be either a comma-separated list of classnames (which may contain wildcards (*)), or an MScript expression that is given access to all of an entity's attributes.")
                .Option(
                    "-notentities",
                    s =>
                    {
                        settings.NotEntityPredicate = Parser.ParseSingleExpression(s);
                        if (settings.NotEntityPredicate == null)
                            settings.NotEntityClassnames = ParseCommaSeparatedList(s);
                    },
                    "Entities that match this filter will be excluded from the output map. The filter can be either a comma-separated list of classnames (which may contain wildcards (*)), or an MScript expression that is given access to all of an entity's attributes.")

                // Cordoning:
                .Section("Cordon area:")
                .Option(
                    "-cordonarea",
                    s => settings.CordonArea = ParseBoundingBox(s),
                    "Exclude anything outside the specified cordon area. Format is \"x1 y1 z1 x2 y2 z2\".")
                .Switch(
                    "-jmfcordonarea",
                    () => settings.UseJmfCordonArea = true,
                    "Exclude anything outside the cordon area defined in the input .jmf file, if it contains a cordon area.")
                .Option(
                    "-cordonentity",
                    s => settings.CordonEntity = s,
                    "Exclude anything outside the bounding box of the specified entity.")
                .Switch(
                    "-keepcordonentity",
                    () => settings.KeepCordonEntity = true,
                    "Do not remove the cordon entity.")
                .Option(
                    "-cordontexture",
                    s => settings.CordonTexture = s,
                    "The texture that will be applied to the cordon brushes. Default value is \"BLACK\".")
                .Option(
                    "-cordonpadding",
                    s => settings.CordonPadding = double.Parse(s),
                    "How far the cordon brushes should extend beyond the map's leftover content. Default value is 16. This is the default behavior, which matches how Hammer creates cordon brushes.")
                .Option(
                    "-cordonthickness",
                    s => settings.CordonThickness = double.Parse(s),
                    "This setting gives cordon brushes a fixed thickness. This may cause leaks because not all of the map's leftover content may be covered. This matches J.A.C.K.'s behavior.")

                // Logging:
                .Section("Logging:")
                .Option(
                    "-log",
                    s => { settings.LogLevel = (LogLevel)Enum.Parse(typeof(LogLevel), s, true); },
                    $"Sets the log level. Valid options are: {GetOptions<LogLevel>()}. Default value is {ToString(LogLevel.Info)}.")
                .Option(
                    "-log-path",
                    s => settings.LogPath = s,
                    "Sets the log file path. The default is INPUT_PATH.mess-convert.log.")

                // Input/output paths:
                .Argument(
                    s => settings.InputPath = FileSystem.GetFullPath(s, Directory.GetCurrentDirectory()),
                    "Input map file. Accepted formats are .map (valve220), .rmf and .jmf.")
                .Argument(
                    s => settings.OutputPath = FileSystem.GetFullPath(s, Directory.GetCurrentDirectory()),
                    "Output map file. Accepted formats are .map, .rmf, .jmf and .obj.");


            double ParseDoubleOrFraction(string input)
            {
                if (!input.Contains('/'))
                    return double.Parse(input);

                var parts = input.Split('/', 2, StringSplitOptions.TrimEntries);
                return double.Parse(parts[0]) / double.Parse(parts[1]);
            }

            string[] ParseCommaSeparatedList(string input)
                => Macros.Util.ParseCommaSeparatedList(input).ToArray();

            BoundingBox ParseBoundingBox(string input)
            {
                var values = input.Split()
                    .Select(double.Parse)
                    .ToArray();

                return new BoundingBox(
                    new Vector3D(Math.Min(values[0], values[3]), Math.Min(values[1], values[4]), Math.Min(values[2], values[5])),
                    new Vector3D(Math.Max(values[0], values[3]), Math.Max(values[1], values[4]), Math.Max(values[2], values[5])));
            }

            TEnum ParseOption<TEnum>(string input) where TEnum : struct, Enum
                => (TEnum)Enum.Parse(typeof(TEnum), input, true);

            string GetOptions<TEnum>() where TEnum : struct, Enum
                => string.Join(", ", Enum.GetValues<TEnum>().Select(value => value.ToString().ToLowerInvariant()));

            string ToString<TEnum>(TEnum value) where TEnum : struct, Enum
                => value.ToString().ToLowerInvariant();
        }

        private static ILogger CreateLogger(LogLevel logLevel, string? logPath)
        {
            if (logLevel == LogLevel.Off || string.IsNullOrEmpty(logPath))
                return new ConsoleLogger(logLevel);

            return new MultiLogger(new ConsoleLogger(logLevel), new FileLogger(logPath, logLevel));
        }

        private static void ShowHelp(CommandLine commandLine)
        {
            using (var output = Console.OpenStandardOutput())
            using (var writer = new StreamWriter(output, leaveOpen: true))
            {
                writer.WriteLine($"MESS v{Program.MessVersion}: Macro Entity Scripting System");
                writer.WriteLine();
                writer.WriteLine("Conversion mode");
                writer.WriteLine();
                commandLine.ShowDescriptions(writer);
            }
        }


        private static void ApplyVisGroupFiltering(Map map, ConvertSettings settings, ILogger logger)
        {
            if (settings.OnlyVisGroups != null || settings.NotVisGroups != null || settings.NoInvisibleVisGroups || settings.NoVisibleVisGroups || settings.NoOmittedLayers)
            {
                var includeNamePattern = Macros.Util.CreateWildcardNamesPattern(settings.OnlyVisGroups);
                var excludeNamePattern = Macros.Util.CreateWildcardNamesPattern(settings.NotVisGroups);

                var excludedVisGroups = map.VisGroups
                    .Where(MustBeExcluded)
                    .ToArray();

                foreach (var visGroup in excludedVisGroups)
                {
                    logger.Info($"Excluding VIS group '{visGroup.Name}'.");
                    map.RemoveVisGroup(visGroup, removeContent: true);
                }


                bool MustBeExcluded(VisGroup visGroup)
                {
                    if (excludeNamePattern != null && Regex.IsMatch(visGroup.Name ?? "", excludeNamePattern)) return true;
                    if (includeNamePattern != null && !Regex.IsMatch(visGroup.Name ?? "", includeNamePattern)) return true;
                    if (settings.NoInvisibleVisGroups && !visGroup.IsVisible) return true;
                    if (settings.NoVisibleVisGroups && visGroup.IsVisible) return true;
                    if (settings.NoOmittedLayers && visGroup is TBLayer tbLayer && tbLayer.IsOmittedFromExport) return true;
                    return false;
                }
            }

            if (settings.OnlyVisGroupObjects)
            {
                var excludedBrushes = map.WorldGeometry
                    .Where(brush => !brush.GetVisGroups(map.VisGroupAssignment).Any())
                    .ToArray();
                map.RemoveBrushes(excludedBrushes);

                var excludedEntities = map.Entities
                    .Where(entity => !entity.GetVisGroups(map.VisGroupAssignment).Any())
                    .ToArray();
                map.RemoveEntities(excludedEntities);

                logger.Info($"Excluded {excludedBrushes.Length} brushes and {excludedEntities.Length} entities that did not belong to any VIS group.");
            }
        }

        private static void ApplyEntityFiltering(Map map, ConvertSettings settings, ILogger logger, out bool excludeWorldspawn)
        {
            excludeWorldspawn = false;
            if (settings.OnlyEntityClassnames == null && settings.NotEntityClassnames == null && settings.OnlyEntityPredicate == null && settings.NotEntityPredicate == null)
                return;


            var includeClassnamePattern = Macros.Util.CreateWildcardNamesPattern(settings.OnlyEntityClassnames);
            var excludeClassnamePattern = Macros.Util.CreateWildcardNamesPattern(settings.NotEntityClassnames);

            var baseContext = Evaluation.DefaultContext();
            NativeUtils.RegisterInstanceMethods(baseContext, new StandardMacroExpansionFunctions(new Dictionary<string, object?>(), settings.InputPath, new Random(), logger));

            var excludedEntities = map.Entities
                .Where(MustBeExcluded)
                .ToArray();
            map.RemoveEntities(excludedEntities);

            if (MustBeExcluded(map.Worldspawn))
            {
                excludeWorldspawn = true;
                map.RemoveBrushes(map.WorldGeometry.ToArray());
                // TODO: Remove map properties, too?
            }


            bool MustBeExcluded(Entity entity)
            {
                var context = baseContext;
                if (settings.OnlyEntityPredicate != null || settings.NotEntityPredicate != null)
                {
                    var unevaluatedProperties = entity.Properties.ToDictionary(
                        property => property.Key,
                        property => Evaluation.ParseMScriptValue(property.Value));
                    context = new EvaluationContext(unevaluatedProperties, baseContext);
                }

                if (excludeClassnamePattern != null && Regex.IsMatch(entity.ClassName, excludeClassnamePattern))
                {
                    return true;
                }
                else if (settings.NotEntityPredicate != null)
                {
                    var result = Evaluator.Evaluate(settings.NotEntityPredicate, context);
                    if (Interpreter.IsTrueAndNotZero(result))
                        return true;
                }

                if (includeClassnamePattern != null && !Regex.IsMatch(entity.ClassName, includeClassnamePattern))
                {
                    return true;
                }
                else if (settings.OnlyEntityPredicate != null)
                {
                    var result = Evaluator.Evaluate(settings.OnlyEntityPredicate, context);
                    if (!Interpreter.IsTrueAndNotZero(result))
                        return true;
                }

                return false;
            }
        }

        private static void ApplyCordonSettings(Map map, ConvertSettings settings, ILogger logger)
        {
            var cordonArea = settings.CordonArea;
            if (!string.IsNullOrEmpty(settings.CordonEntity))
            {
                var cordonEntity = map.Entities.FirstOrDefault(entity => entity.ClassName == settings.CordonEntity);
                if (cordonEntity != null)
                {
                    logger.Info("Using bounding box from cordon entity as cordon area.");
                    cordonArea = cordonEntity.BoundingBox;

                    if (!settings.KeepCordonEntity)
                        map.RemoveEntity(cordonEntity);
                }
                else
                {
                    logger.Info("No cordon entity found in input map.");
                }
            }
            else if (settings.UseJmfCordonArea)
            {
                if (map is JmfMap jmfMap && jmfMap.CordonArea != null)
                {
                    logger.Info("Using cordon area from .jmf input map.");
                    cordonArea = jmfMap.CordonArea;
                }
                else
                {
                    logger.Info("No cordon area found in input map.");
                }
            }

            if (cordonArea == null)
                return;


            logger.Info($"Applying cordon area ({cordonArea.Value.Min} to {cordonArea.Value.Max}).");

            // Remove all brushes and entities whose bounding boxes are completely outside the cordon area.
            // NOTE: This also removes point entities that are exactly at the cordon area's boundaries. Hammer also does this, JACK does not.
            map.RemoveBrushes(map.WorldGeometry.Where(brush => !cordonArea.Value.Touches(brush.BoundingBox)));
            map.RemoveEntities(map.Entities.Where(entity => !cordonArea.Value.Touches(entity.BoundingBox)));


            // Seal off the cordon area:
            BoundingBox cordonOuterArea;
            if (settings.CordonThickness != null)
            {
                // This behavior adds cordon brushes with a fixed thickness. This matches JACK's behavior, but it may cause leaks because not all content may be covered:
                cordonOuterArea = cordonArea.Value.ExpandBy(Math.Max(1, settings.CordonThickness.Value));
            }
            else
            {
                // The default behavior is to cover all leftover map content with cordon brushes, which prevents brush entities
                // that are partially outside the cordon area from causing leaks. This matches Hammer's behavior:
                var mapBoundingBox = cordonArea.Value
                    .CombineWith(map.Worldspawn.BoundingBox)
                    .CombineWith(BoundingBox.FromBoundingBoxes(map.Entities.Select(entity => entity.BoundingBox)));
                cordonOuterArea = mapBoundingBox.ExpandBy(Math.Max(0, settings.CordonPadding ?? 16f));
            }
            var cordonTexture = settings.CordonTexture ?? Textures.Black;
            AddCordonSealingBrushes(map, cordonArea.Value, cordonOuterArea, cordonTexture);
        }

        private static void AddCordonSealingBrushes(Map map, BoundingBox cordonArea, BoundingBox cordonOuterArea, string cordonTexture)
        {
            var inner = cordonArea;
            var outer = cordonOuterArea;

            var cordonBrushes = new[] {
                Shapes.Block(new BoundingBox(new Vector3D(outer.Min.X, outer.Min.Y, inner.Max.Z), new Vector3D(outer.Max.X, outer.Max.Y, outer.Max.Z)), cordonTexture), // Top
                Shapes.Block(new BoundingBox(new Vector3D(outer.Min.X, outer.Min.Y, outer.Min.Z), new Vector3D(outer.Max.X, outer.Max.Y, inner.Min.Z)), cordonTexture), // Bottom
                Shapes.Block(new BoundingBox(new Vector3D(outer.Min.X, inner.Max.Y, inner.Min.Z), new Vector3D(outer.Max.X, outer.Max.Y, inner.Max.Z)), cordonTexture), // Back
                Shapes.Block(new BoundingBox(new Vector3D(outer.Min.X, outer.Min.Y, inner.Min.Z), new Vector3D(outer.Max.X, inner.Min.Y, inner.Max.Z)), cordonTexture), // Front
                Shapes.Block(new BoundingBox(new Vector3D(inner.Max.X, inner.Min.Y, inner.Min.Z), new Vector3D(outer.Max.X, inner.Max.Y, inner.Max.Z)), cordonTexture), // Right
                Shapes.Block(new BoundingBox(new Vector3D(outer.Min.X, inner.Min.Y, inner.Min.Z), new Vector3D(inner.Min.X, inner.Max.Y, inner.Max.Z)), cordonTexture), // Left
            };
            map.AddBrushes(cordonBrushes);
        }


        private static IEnumerable<(Map, string)> SplitMap(Map map, SplitOutput splitMode, bool excludeWorldspawn, string inputMapName, string outputFilePathFormat)
        {
            switch (splitMode)
            {
                default:
                case SplitOutput.NoSplit:
                    yield return (map, GetOutputFilePath(outputFilePathFormat, entity: map.Worldspawn));
                    break;

                case SplitOutput.Layer:
                    foreach ((var outputMap, var visGroup) in MapSplitter.SplitByVisGroup(map))
                    {
                        var outputFilePath = GetOutputFilePath(outputFilePathFormat, layer: visGroup, noLayer: visGroup is null);
                        yield return (outputMap, outputFilePath);
                    }
                    break;

                case SplitOutput.Group:
                    foreach ((var outputMap, var group) in MapSplitter.SplitByGroup(map))
                    {
                        var outputFilePath = GetOutputFilePath(outputFilePathFormat, group: group, noGroup: group is null);
                        yield return (outputMap, outputFilePath);
                    }
                    break;

                case SplitOutput.Entity:
                    var entityID = 0;
                    foreach ((var outputMap, var entity) in MapSplitter.SplitByEntity(map, excludeWorldspawn))
                    {
                        var outputFilePath = GetOutputFilePath(outputFilePathFormat, entity: entity, entityID: entityID);
                        entityID += 1;

                        yield return (outputMap, outputFilePath);
                    }
                    break;
            }


            string GetOutputFilePath(string outputFilePathFormat, VisGroup? layer = null, Mapping.Group? group = null, Entity? entity = null, int? entityID = null, int? brushID = null, bool noLayer = false, bool noGroup = false)
            {
                var mapName = Regex.Replace(outputFilePathFormat, @"\{([^\}]+)\}", match =>
                {
                    var placeholder = match.Groups[1].Value;
                    switch (placeholder)
                    {
                        case Placeholders.MapName: return inputMapName;
                        case Placeholders.LayerName: return layer?.Name ?? (noLayer ? "no_layer" : "");
                        case Placeholders.LayerId: return layer?.ID.ToString() ?? (noLayer ? "no_layer" : "");
                        case Placeholders.GroupId: return group?.ID.ToString() ?? (noGroup ? "no_group" : "");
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

                return mapName;
            }
        }

        private static void ApplySplitOrigin(Map map, SplitOutput splitMode, SplitOrigin splitOrigin)
        {
            var newOrigin = GetNewOrigin();
            if (newOrigin != null)
            {
                var offsetTransform = new Transform(1, new Vector3D(1, 1, 1), Matrix3x3.Identity, -newOrigin.Value);

                foreach (var brush in map.WorldGeometry)
                    brush.ApplyTransform(offsetTransform);

                foreach (var entity in map.Entities)
                    entity.ApplyOffset(offsetTransform.Offset);
            }


            Vector3D? GetNewOrigin()
            {
                switch (splitOrigin)
                {
                    default:
                    case SplitOrigin.Global:
                        return null;

                    case SplitOrigin.Center:
                    case SplitOrigin.Top:
                    case SplitOrigin.Bottom:
                    {
                        if (!map.WorldGeometry.Any() && !map.Entities.Any())
                            return null;

                        var boundingBox = new BoundingBox();
                        foreach (var brush in map.WorldGeometry)
                            boundingBox = boundingBox.CombineWith(brush.BoundingBox);

                        foreach (var entity in map.Entities)
                            boundingBox = boundingBox.CombineWith(entity.BoundingBox);


                        // Select new origin:
                        var origin = boundingBox.Center;
                        if (splitOrigin == SplitOrigin.Top)
                            origin = new Vector3D(origin.X, origin.Y, boundingBox.Max.Z);
                        else if (splitOrigin == SplitOrigin.Bottom)
                            origin = new Vector3D(origin.X, origin.Y, boundingBox.Min.Z);

                        return origin;
                    }

                    case SplitOrigin.OriginBrush:
                    {
                        if (splitMode == SplitOutput.Entity)
                        {
                            var entity = map.Entities.FirstOrDefault();
                            return entity?.Brushes.FirstOrDefault(MappingExtensions.IsOriginBrush)?.BoundingBox.Center;
                        }
                        else
                        {
                            return map.WorldGeometry.FirstOrDefault(MappingExtensions.IsOriginBrush)?.BoundingBox.Center;
                        }
                    }

                    case SplitOrigin.Origin:
                    {
                        if (splitMode != SplitOutput.Entity)
                            return null;

                        var entity = map.Entities.FirstOrDefault();
                        return entity?.Origin;
                    }
                }
            }
        }


        private static FileLoadSettings CreateFileLoadSettings(ConvertSettings settings)
        {
            var mapFormat = MapFile.GetMapFileFormat(settings.InputPath);
            switch (mapFormat)
            {
                case MapFileFormat.Map: return CreateMapFileLoadSettings(settings);
                case MapFileFormat.Rmf: return CreateRmfFileLoadSettings(settings);
            }

            var fileLoadSettings = new FileLoadSettings();
            SetFileLoadSettings(fileLoadSettings, settings);
            return fileLoadSettings;
        }

        private static MapFileLoadSettings CreateMapFileLoadSettings(ConvertSettings settings)
        {
            var fileLoadSettings = new MapFileLoadSettings();
            SetFileLoadSettings(fileLoadSettings, settings);

            if (settings.TrenchBroomFuncGroup != null) fileLoadSettings.TrenchbroomGroupHandling = settings.TrenchBroomFuncGroup.Value;
            if (settings.InvalidBrushHandling != null) fileLoadSettings.InvalidBrushHandling = settings.InvalidBrushHandling.Value;
            return fileLoadSettings;
        }

        private static RmfFileLoadSettings CreateRmfFileLoadSettings(ConvertSettings settings)
        {
            var fileLoadSettings = new RmfFileLoadSettings();
            SetFileLoadSettings(fileLoadSettings, settings);

            if (settings.RmfSpawnflagProperty != null) fileLoadSettings.SpawnflagsPropertyHandling = settings.RmfSpawnflagProperty.Value;
            return fileLoadSettings;
        }

        private static void SetFileLoadSettings(FileLoadSettings fileLoadSettings, ConvertSettings settings)
        {
            if (settings.DuplicateKeys != null) fileLoadSettings.DuplicateKeyHandling = settings.DuplicateKeys.Value;
        }


        private static FileSaveSettings CreateFileSaveSettings(ConvertSettings settings)
        {
            var mapFormat = MapFile.GetMapFileFormat(settings.OutputPath);
            switch (mapFormat)
            {
                case MapFileFormat.Map: return CreateMapFileSaveSettings(settings);
                case MapFileFormat.Rmf: return CreateRmfFileSaveSettings(settings);
                case MapFileFormat.Jmf: return CreateJmfFileSaveSettings(settings);
                case MapFileFormat.Obj: return CreateObjFileSaveSettings(settings);
            }

            var fileSaveSettings = new FileSaveSettings();
            SetFileSaveSettings(fileSaveSettings, settings);
            return fileSaveSettings;
        }

        private static MapFileSaveSettings CreateMapFileSaveSettings(ConvertSettings settings)
        {
            var fileSaveSettings = new MapFileSaveSettings();
            SetFileSaveSettings(fileSaveSettings, settings);

            if (settings.MapDecimals != null) fileSaveSettings.DecimalsCount = settings.MapDecimals.Value;
            if (settings.MapFormat != null) fileSaveSettings.FileVariant = settings.MapFormat.Value;
            if (settings.TrenchBroomGameName != null) fileSaveSettings.TrenchbroomGameName = settings.TrenchBroomGameName;
            return fileSaveSettings;
        }

        private static RmfFileSaveSettings CreateRmfFileSaveSettings(ConvertSettings settings)
        {
            var fileSaveSettings = new RmfFileSaveSettings();
            SetFileSaveSettings(fileSaveSettings, settings);

            if (settings.RmfVersion != null) fileSaveSettings.FileVersion = settings.RmfVersion.Value;
            return fileSaveSettings;
        }

        private static JmfFileSaveSettings CreateJmfFileSaveSettings(ConvertSettings settings)
        {
            var fileSaveSettings = new JmfFileSaveSettings();
            SetFileSaveSettings(fileSaveSettings, settings);

            if (settings.JmfVersion != null) fileSaveSettings.FileVersion = settings.JmfVersion.Value;
            return fileSaveSettings;
        }

        private static ObjFileSaveSettings CreateObjFileSaveSettings(ConvertSettings settings)
        {
            var fileSaveSettings = new ObjFileSaveSettings();
            SetFileSaveSettings(fileSaveSettings, settings);

            if (settings.ObjMtlFilePath != null) fileSaveSettings.MtlFilePath = settings.ObjMtlFilePath;
            if (settings.ObjTexturePathFormat != null) fileSaveSettings.TexturePathFormat = settings.ObjTexturePathFormat;
            if (settings.ObjObjectGrouping != null) fileSaveSettings.ObjectGrouping = settings.ObjObjectGrouping.Value;
            if (settings.ObjObjectNameFormat != null) fileSaveSettings.ObjectNameFormat = settings.ObjObjectNameFormat;
            if (settings.ObjScale != null) fileSaveSettings.Scale = settings.ObjScale.Value;
            if (settings.ObjUpAxis != null) fileSaveSettings.UpAxis = settings.ObjUpAxis.Value;

            fileSaveSettings.TexturesDirectories.AddRange(settings.TextureDirectories);
            fileSaveSettings.TexturesDirectories.Add(Path.GetDirectoryName(settings.InputPath) ?? "");

            if (settings.UseDefaultObjSkipTextures)
            {
                fileSaveSettings.SkipTextures.Add(Textures.Null);
                fileSaveSettings.SkipTextures.Add(Textures.Skip);
            }
            else
            {
                foreach (var textureName in settings.ObjSkipTextures)
                    fileSaveSettings.SkipTextures.Add(textureName);
            }

            return fileSaveSettings;
        }

        private static void SetFileSaveSettings(FileSaveSettings fileSaveSettings, ConvertSettings settings)
        {
            if (settings.KeyValueTooLong != null) fileSaveSettings.KeyValueTooLongHandling = settings.KeyValueTooLong.Value;
            if (settings.TextureNameTooLong != null) fileSaveSettings.TextureNameTooLongHandling = settings.TextureNameTooLong.Value;
            if (settings.InvalidKeyValue != null) fileSaveSettings.KeyValueInvalidCharacterHandling = settings.InvalidKeyValue.Value;
            if (settings.KeyValueReplacement != null) fileSaveSettings.KeyValueInvalidCharacterReplacement = settings.KeyValueReplacement;
            if (settings.InvalidTextureName != null) fileSaveSettings.TextureNameInvalidCharacterHandling = settings.InvalidTextureName.Value;
            if (settings.TextureNameReplacement != null) fileSaveSettings.TextureNameInvalidCharacterReplacement = settings.TextureNameReplacement;
            if (settings.VisGroups != null) fileSaveSettings.TooManyVisGroupsHandling = settings.VisGroups.Value;
        }
    }
}
