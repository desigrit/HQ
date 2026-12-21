namespace HQ;

public sealed record SpeechModel(string Id, string Title, int SizeMb, string Detail)
{
    public string Size => SizeMb < 1000 ? $"{SizeMb} MB" : $"{SizeMb / 1000d:0.##} GB";
}

public sealed record ModelStatus(string Id, bool Ready, bool Recommended, int Lag, string Device);

// Mirror the stable entries in Sunno's pinned catalog. Keep choices available before Python starts.
public static class SpeechModels
{
    public static readonly SpeechModel[] All = [
        new("large-v3", "Whisper Large v3", 3090, "Highest accuracy across accents"),
        new("distil-large-v3", "Distil Large v3", 1520, "Faster than Large, English only"),
        new("medium", "Whisper Medium", 1530, "Detailed multilingual captions"),
        new("small", "Whisper Small", 490, "More accurate than Base"),
        new("base", "Whisper Base", 145, "Lightweight, multilingual"),
        new("stream-en", "Zipformer", 69, "English streaming, no punctuation")
    ];
    public static SpeechModel Find(string? id) => All.FirstOrDefault(x => x.Id == id) ?? All.First(x => x.Id == "base");
}
