namespace Ledgergate.Core.Pii;

public sealed record PiiMatch(string Kind, int Start, int Length);

public enum PiiMode { LogOnly, Mask, Block }

/// <summary>
/// Finds personal information in text. v0.1 ships regex and checksum detectors for AU identifiers
/// (TFN, Medicare, ABN, driver licence formats), emails and phones (Weekend 4).
/// Presidio or Azure AI Language can plug in later behind the same interface.
/// </summary>
public interface IPiiDetector
{
    string Kind { get; }
    IEnumerable<PiiMatch> Detect(string text);
}
