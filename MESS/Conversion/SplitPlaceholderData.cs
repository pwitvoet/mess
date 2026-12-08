using MESS.Common;
using System.Text.RegularExpressions;

namespace MESS.Conversion
{
    public class SplitPlaceholderData
    {
        public string? MapName { get; set; }
        public string? LayerName { get; set; }
        public string? LayerID { get; set; }
        public string? GroupID { get; set; }
        public string? EntityID { get; set; }
        public string? BrushID { get; set; }
        public IDictionary<string, string>? EntityProperties { get; set; }


        public string ReplacePlaceholders(string formatString)
        {
            return Regex.Replace(formatString, @"\{([^\}]+)\}", match =>
            {
                var placeholder = match.Groups[1].Value;
                switch (placeholder)
                {
                    case Placeholders.MapName: return MapName ?? "";
                    case Placeholders.LayerName: return LayerName ?? "";
                    case Placeholders.LayerId: return LayerID ?? "";
                    case Placeholders.GroupId: return GroupID ?? "";
                    case Placeholders.EntityId: return EntityID ?? "";
                    case Placeholders.BrushId: return BrushID ?? "";
                }

                if (placeholder.StartsWith(Placeholders.EntityPropertyPrefix))
                {
                    if (EntityProperties is null)
                        return "";

                    var key = placeholder.Substring(Placeholders.EntityPropertyPrefix.Length);
                    return EntityProperties.TryGetValue(key, out var value) ? value : "";
                }

                return match.Value;
            });
        }
    }
}
