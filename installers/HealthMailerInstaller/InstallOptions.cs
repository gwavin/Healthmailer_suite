namespace HealthMailerInstaller;

internal sealed record InstallOptions(
    string HandoffRoot,
    bool SendMail = false,
    bool LiveSendingApproved = false,
    int SentPrescriptionRetentionDays = 14);
