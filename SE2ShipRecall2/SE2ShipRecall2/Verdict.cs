namespace SE2ShipRecall2;

internal sealed record Verdict(bool Ok, string Reason, int DownDir, float Twr, bool Drive = false);
