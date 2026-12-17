using System.Collections.Generic;
using System.Text.Json;

namespace VioletHud {
  // Minimal typed projection of the /api/state payload.
  public class SensorSnap {
    static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
    static readonly string[] RequiredSections = { "cpu", "gpu", "mem", "net", "disk" };

    public long t { get; set; }
    public CpuSnap cpu    { get; set; } = new CpuSnap();
    public GpuSnap gpu    { get; set; } = new GpuSnap();
    public MemSnap mem    { get; set; } = new MemSnap();
    public NetSnap net    { get; set; } = new NetSnap();
    public DiskSnap disk  { get; set; } = new DiskSnap();
    public ModeSnap mode  { get; set; }
    public ModeSnap gpuMode { get; set; }
    public ProxySnap proxy  { get; set; }

    public static SensorSnap Parse(string json) {
      using var doc = JsonDocument.Parse(json);
      var root = doc.RootElement;
      if (root.ValueKind != JsonValueKind.Object) return null;
      foreach (string section in RequiredSections)
        if (!root.TryGetProperty(section, out var part) || part.ValueKind != JsonValueKind.Object)
          return null;
      var snap = root.Deserialize<SensorSnap>(JsonOptions);
      return snap.t > 0 ? snap : null;
    }
  }
  public class CoreLoad { public double? value { get; set; } }
  public class CoreTemp { public double? value { get; set; } }
  public class CpuSnap {
    public double? temp    { get; set; }
    public double? load    { get; set; }
    public double? clock   { get; set; }
    public double? power   { get; set; }
    public double? voltage { get; set; }
    public double? nominalMhz { get; set; }
    public string  name    { get; set; }
    public List<CoreTemp> coreTemps { get; set; }
    public List<CoreLoad> coreLoads { get; set; }
  }
  public class GpuSnap {
    public string  name        { get; set; }
    public double? temp         { get; set; }
    public double? load         { get; set; }
    public double? hotspot      { get; set; }
    public double? clock        { get; set; }
    public double? memClock     { get; set; }
    public double? memClockMax  { get; set; }
    public double? power        { get; set; }
    public double? powerLimit   { get; set; }
    public double? vramUsed     { get; set; }
    public double? vramTotal    { get; set; }
    public double? vramFree     { get; set; }
    public double? vramReserved { get; set; }
    public double? memLoad      { get; set; }
  }
  public class MemDimmSnap {
    public string  name       { get; set; }
    public int?    slot       { get; set; }
    public double? capacityGb { get; set; }
    public double? speedMt    { get; set; }
    public double? temp       { get; set; }
  }
  public class MemSnap {
    public double? pct          { get; set; }
    public double? used         { get; set; }
    public double? total        { get; set; }
    public double? free         { get; set; }
    public double? commitUsed   { get; set; }
    public double? commitLimit  { get; set; }
    public double? cache        { get; set; }
    public double? poolPaged    { get; set; }
    public double? poolNonpaged { get; set; }
    public double? processes    { get; set; }
    public double? threads      { get; set; }
    public List<MemDimmSnap> dimms { get; set; }
  }
  public class NetSnap  { public double? rx { get; set; } public double? tx { get; set; } }
  public class DiskSnap { public double? read { get; set; } public double? write { get; set; } }
  public class ModeSnap { public string id { get; set; } public string label { get; set; } }
  public class ProxyGeoSnap {
    public string ip { get; set; }
    public string country { get; set; }
    public string region { get; set; }
    public string city { get; set; }
    public string isp { get; set; }
    public string asn { get; set; }
  }
  public class ProxyIpSnap {
    public ProxyGeoSnap proxy { get; set; }
    public ProxyGeoSnap direct { get; set; }
    public bool? same { get; set; }
    public long? at { get; set; }
  }
  public class ProxyProcSnap {
    public string name { get; set; }
    public double? conns { get; set; }
    public double? up { get; set; }
    public double? down { get; set; }
    public double? rateUp { get; set; }
    public double? rateDown { get; set; }
    public string rule { get; set; }
    public string rulePayload { get; set; }
    public string chain { get; set; }
  }
  public class ProxySnap {
    public bool ok     { get; set; }
    public string node { get; set; }
    public double? delay { get; set; }
    public string reason { get; set; }
    public string mode   { get; set; }
    public bool? tun     { get; set; }
    public string group  { get; set; }
    public string type   { get; set; }
    public double? conns  { get; set; }
    public double? up     { get; set; }
    public double? down   { get; set; }
    public double? rateUp   { get; set; }
    public double? rateDown { get; set; }
    public List<string> chain { get; set; }
    public List<ProxyProcSnap> procs { get; set; }
    public ProxyIpSnap ip { get; set; }
  }
}
