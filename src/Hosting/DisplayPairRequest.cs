namespace Sufficit.Telephony.Panel.Hosting;

/// <summary>Body posted by the Blazor panel access screen to pair a waiting display.</summary>
public sealed record DisplayPairRequest(string? Code, string? EnrollmentCode);
