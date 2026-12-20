public partial class Secrets
{
    // The publish workflow supplies the DSN. Local Release builds keep Sentry disabled.
    internal static readonly string Dsn = "";
    internal static readonly string OfficialPublicKey = "mock-key";
}
