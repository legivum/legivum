namespace Legivum.Modules.Libraries.Contracts;

// Published from the validated Libraries configuration, shared with its feed consumer.
public sealed record LibrarySyncPolicy(
    int AccessLeaseDays,
    int CursorLifetimeDays,
    int RemovedRetentionDays);
