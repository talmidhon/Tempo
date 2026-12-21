using System.Text.Json.Serialization;

namespace Tempo;

/// <summary>קריאה וכתיבת JSON בלי reflection, כדי שהכיווץ של התוכנה לא יפגע בהן.</summary>
[JsonSerializable(typeof(AppRelease))]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class TempoJsonContext : JsonSerializerContext;
