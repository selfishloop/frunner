namespace Frunner.Protocol;

public enum MessageType : byte { Search = 1, SearchResult = 2, Status = 3, StatusResult = 4, Error = 255 }

public sealed record SearchRequest(string Query, int Max);
public sealed record ResultItem(string Name, string Path, bool IsDirectory, int Score);
public sealed record SearchResponse(IReadOnlyList<ResultItem> Items, double ElapsedMs);

/// <summary>Mode: "mft", "klasör" ya da "hata: …".</summary>
public sealed record VolumeStatus(string Root, string Mode, int Count, bool Ready);
/// <summary>Memory: servisin bellek dökümü (tanı amaçlı çok satırlı metin; eski servis boş döner).</summary>
public sealed record StatusResponse(IReadOnlyList<VolumeStatus> Volumes, string Memory = "");

public interface IIndexHandler
{
    SearchResponse Search(SearchRequest request);
    StatusResponse Status();
}
