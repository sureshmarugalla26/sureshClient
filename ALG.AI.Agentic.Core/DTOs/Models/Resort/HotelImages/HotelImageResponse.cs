using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;


namespace ALG.AI.Agentic.Core.DTOs.Models.Resort.HotelImages
{
    public class HotelImageResponse
    {
        public string? AssistantReply { get; set; } = string.Empty;

        public string? SessionId { get; set; } = string.Empty;

        public List<HotelImage>? HotelImages { get; set; }

        public bool IsImageView { get; set; }
    }

    public class HotelImage
    {
        public string? imageurl { get; set; }

        public string? category { get; set; }
    }

    public class HotelImageResult
    {
        public string? AssistantReply { get; set; } = string.Empty;

        public List<HotelImage>? HotelImages { get; set; }

        public bool IsImageView { get; set; }

        public bool IsMenuView { get; set; }
    }
}
