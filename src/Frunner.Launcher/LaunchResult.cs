namespace Frunner.Launcher;

/// <summary>Mail: Target = Outlook EntryID (Enter maili Outlook'ta açar). Web: Enter bir adresi tarayıcıda açar (ör. "chatgpt …" ile yeni sohbet); geçmişe yazılmaz. Sona eklendi: kullanım veritabanı sayıyı saklar.</summary>
public enum ResultKind { Calculation, App, Folder, File, WebSearch, Web, Mail }

/// <summary>Listede bir satır. Target: açılacak yol/URL; hesapta kopyalanacak sonuç metni.</summary>
public sealed record LaunchResult(ResultKind Kind, string Title, string Subtitle, string Target, int Score, string? Badge = null, bool Recent = false);
