using System.Runtime.InteropServices;

namespace HQ;

public sealed record SpeechModel(string Id, string Title, int SizeMb, string Detail)
{
    public string Size => SizeMb < 1000 ? $"{SizeMb} MB" : $"{SizeMb / 1000d:0.##} GB";
}

public sealed record ModelStatus(string Id, bool Ready, bool Recommended, int Lag);

// Mirror the stable entries in Sunno's pinned catalog. Keep choices available before Python starts.
public static class SpeechModels
{
    public static SpeechModel[] ForArchitecture(bool arm)
    {
        SpeechModel stream = new("stream-en", "Zipformer", 69, "English streaming, no punctuation");
        SpeechModel basic = new("base", "Whisper Base", arm ? 202 : 145, "Lightweight, multilingual");
        if (arm) return [basic, new("tiny", "Whisper Tiny", 129, "Fastest Whisper model on Arm"), stream];
        return [
            new("large-v3", "Whisper Large v3", 3090, "Highest accuracy across accents"),
            new("distil-large-v3", "Distil Large v3", 1520, "Faster than Large, English only"),
            new("medium", "Whisper Medium", 1530, "Detailed multilingual captions"),
            new("small", "Whisper Small", 490, "More accurate than Base"),
            basic, stream
        ];
    }
    public static readonly SpeechModel[] All = ForArchitecture(RuntimeInformation.ProcessArchitecture == Architecture.Arm64);
    public static SpeechModel Find(string? id) => All.FirstOrDefault(x => x.Id == id) ?? All.First(x => x.Id == "base");
}
