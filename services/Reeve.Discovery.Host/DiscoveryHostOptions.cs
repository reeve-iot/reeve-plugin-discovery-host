namespace Reeve.Discovery.Host;

public sealed class DiscoveryHostOptions
{
    public SsdpOptions Ssdp { get; set; } = new();
    public UsbOptions Usb { get; set; } = new();
    public GpuOptions Gpu { get; set; } = new();

    public string? NodeName { get; set; }

    public int GlobalDeadlineSeconds { get; set; } = 90;
}

public sealed class SsdpOptions
{
    public bool Enabled { get; set; } = true;

    public int Rounds { get; set; } = 2;

    public int ResponseTimeoutMs { get; set; } = 5000;

    public string[] ServiceTargets { get; set; } = [];
}

public sealed class UsbOptions
{
    public bool Enabled { get; set; } = true;
}

public sealed class GpuOptions
{
    public bool Enabled { get; set; } = true;
}
