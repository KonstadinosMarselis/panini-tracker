using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace PaniniTracker.Core.Models
{
    public sealed record StickerMetadata(string? Group, string? Category);

    public class StickerDefinition
    {
        public string Code { get; set; } = "";
        public int? Page { get; set; }
        public string? Group { get; init; }
        public string? Category { get; init; }
    }
}
