namespace Sufficit.Telephony.Panel.Operations;

public sealed record AnnouncementPass(Guid AnnouncementId, DateTimeOffset At, string Label, int? ElapsedSeconds, string? Title = null);
