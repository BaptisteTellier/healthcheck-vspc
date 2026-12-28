namespace BaptisteTellier.Plugin.HealthCheck.Analysis;

/// <summary>
/// The names of the checks of the Security &amp; Compliance Analyzer. A server answers with the label or with the key,
/// depending on its version. The list comes from VeeamHub/veeam-healthcheck (VbrConfig.json, MIT, see NOTICE.md).
/// </summary>
public static class BestPractices
{
    public const string ImmutableOrOffline = "ImmutableOrOfflineMediaPresence";
    public const string Mfa = "MfaEnabledInBackupConsole";

    private static readonly Dictionary<string, string> Labels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["WindowsScriptHostDisabled"] = "Windows Script Host should be disabled",
        ["BackupServicesUnderLocalSystem"] = "Backup services should be running under the LocalSystem account",
        ["OutdatedSslAndTlsDisabled"] = "Deprecated versions of SSL and TLS should be disabled",
        ["ManualLinuxHostAuthentication"] = "Unknown Linux servers should not be trusted automatically",
        ["CSmbSigningAndEncryptionEnabled"] = "SMBv3 signing and encryption should be enabled",
        ["ViProxyTrafficEncrypted"] = "Host to proxy traffic encryption should be enabled for the Network transport mode",
        ["JobsTargetingCloudRepositoriesEncrypted"] = "Backup jobs to cloud repositories should use encryption",
        ["LLMNRDisabled"] = "Link-Local Multicast Name Resolution (LLMNR) should be disabled",
        ["ImmutableOrOfflineMediaPresence"] = "Immutable or offline (air gapped) media should be used",
        ["OsBucketsInComplianceMode"] = "Compliance mode should be used for repositories with backup immutability enabled",
        ["BackupServerUpToDate"] = "Latest software updates should be installed",
        ["BackupServerInProductionDomain"] = "Backup server should not be a part of the production domain",
        ["ReverseIncrementalInUse"] = "Reverse incremental backup mode is deprecated and should be avoided",
        ["ConfigurationBackupEncryptionEnabled"] = "Configuration backup encryption is enabled",
        ["WDigestNotStorePasswordsInMemory"] = "WDigest credentials caching should be disabled",
        ["WebProxyAutoDiscoveryDisabled"] = "Web Proxy Auto-Discovery service (WinHttpAutoProxySvc) should be disabled",
        ["ContainBackupCopies"] = "All backups should have at least one copy (the 3-2-1 backup rule)",
        ["SMB1ProtocolDisabled"] = "SMBv1 protocol should be disabled",
        ["EmailNotificationsEnabled"] = "Email notifications should be enabled",
        ["RemoteRegistryDisabled"] = "Remote Registry service (RemoteRegistry) should be disabled",
        ["PasswordsRotation"] = "Credentials and encryption passwords should be rotated at least annually",
        ["WinRmServiceDisabled"] = "Windows Remote Management (WinRM) service should be disabled",
        ["MfaEnabledInBackupConsole"] = "MFA for the backup console should be enabled",
        ["HardenedRepositorySshDisabled"] = "Hardened repositories should have the SSH Server disabled",
        ["LinuxServersUsingSSHKeys"] = "Linux servers should have password-based authentication disabled",
        ["RemoteDesktopServiceDisabled"] = "Remote Desktop Service (TermService) should be disabled",
        ["ConfigurationBackupEnabled"] = "Configuration backup is enabled",
        ["WindowsFirewallEnabled"] = "Windows firewall is enabled",
        ["FirewallEnabled"] = "Firewall should be enabled",
        ["ConfigurationBackupEnabledAndEncrypted"] = "Configuration backup should be enabled and use encryption",
        ["HardenedRepositoryNotVirtual"] = "Hardened repositories should not be hosted in virtual machines",
        ["ConfigurationBackupRepositoryNotLocal"] = "The configuration backup must not be stored on the backup server",
        ["PostgreSqlUseRecommendedSettings"] = "PostgreSQL server should be configured with recommended settings",
        ["LossProtectionEnabled"] = "Password loss protection should be enabled",
        ["TrafficEncryptionEnabled"] = "Network traffic encryption should be enabled in the backup network",
        ["NetBiosDisabled"] = "NetBIOS protocol should be disabled on all network interfaces",
        ["HardenedRepositoryNotContainsNBDProxies"] = "Hardened repositories should not be used as backup proxy servers due to expanded attack surface",
        ["LsassProtectedProcess"] = "Local Security Authority Server Service (LSASS) should be set to run as a protected process",
        ["PasswordsComplexityRules"] = "Backup encryption passwords should follow length and complexity recommendations",
        ["EncryptionPasswordsComplexityRules"] = "Backup encryption passwords should follow length and complexity recommendations",
        ["CredentialsPasswordsComplexityRules"] = "Saved credentials should follow password length and complexity recommendations",
        ["CredentialsGuardConfigured"] = "Credential Guard should be enabled",
        ["LinuxAuditBinariesOwnerIsRoot"] = "Audit binaries should be owned by root",
        ["LinuxAuditdConfigured"] = "Auditd should be enabled and configured to forward audit logs",
        ["LinuxDisableProblematicServices"] = "Services with known security issues should be disabled",
        ["LinuxOsHasVaRandomization"] = "Address space layout randomization (ASLR) should be used",
        ["LinuxOsIsFipsEnabled"] = "OS should be in FIPS mode",
        ["LinuxOsUsesTcpSyncookies"] = "OS should be configured to use TCP syncookies",
        ["LinuxUsePasswordPolicy"] = "Password policy should be configured to enforce passwords length and complexity rules for local accounts",
        ["SecureBootEnable"] = "Secure Boot should be enabled",
        ["LinuxUseSecurityModule"] = "System should use a security module",
        ["LinuxWorldDirectoriesPermissions"] = "World-writable directories should not be executable",
        ["BackupServerHighAvailabilityEnabled"] = "High Availability cluster should be configured for this backup server",
    };

    /// <summary>The label to show. A name this version does not know is shown as it is.</summary>
    public static string Label(string name) => Labels.GetValueOrDefault(name, name);

    public static bool Is(string name, string key) =>
        string.Equals(name, key, StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, Label(key), StringComparison.OrdinalIgnoreCase);
}
