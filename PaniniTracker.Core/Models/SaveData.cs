using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace PaniniTracker.Core.Models
{
    public class SaveData
    {
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<string, StickerMetadata>? Metadata { get; set; }

        public List<string> All { get; set; } = new();

        public List<string> Owned { get; set; } = new();

        public List<string> Ignored { get; set; } = new();

        public Dictionary<string, int> Pages { get; set; } = new();

        public Dictionary<string, int> Duplicates { get; set; } = new();
    }
}
