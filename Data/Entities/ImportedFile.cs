using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;

namespace AuctioneerStats.Data.Entities;

public class ImportedFile
{
    public int Id { get; set; }
    public string FileHash { get; set; } = "";
    public string OriginalFileName { get; set; } = "";

    public long FileSizeBytes { get; set; }

    // UTC timestamps (timezone info superfluous for storage)
    public DateTimeOffset ImportedAt { get; set; }
    public DateTimeOffset EarliestScannedAt { get; set; }
    public DateTimeOffset LatestScannedAt { get; set; }
    public int RecordsImported { get; set; }

    [NotMapped]
    public ICollection<AuctionEntry> AuctionEntries { get; set; } = new List<AuctionEntry>();
}
