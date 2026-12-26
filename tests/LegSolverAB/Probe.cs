using System.Security.Cryptography;
public interface Probe
{
    void Drive(int frame);
    long Solve();
    void Hash(IncrementalHash hash);
    double Planted();
    void AssertSolved();
    void FlipContact();
    void AuditPelvis(IncrementalHash hash);
}
