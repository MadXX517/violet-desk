using System;
using System.Collections;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using VioletDock.App;

// Port of Get-Groups. Groups are ordered by first-seen sequence like the real taskbar,
// because EnumWindows returns Z-order and icons would otherwise shuffle on activation.
namespace VioletDock {
  public static partial class Program {
    static readonly Dictionary<string, string> titleSeen = new Dictionary<string, string>();
    static readonly Dictionary<string, long> attention = new Dictionary<string, long>();
    static readonly Dictionary<string, int> groupSeq = new Dictionary<string, int>();
    static readonly List<string> groupOrder = new List<string>();
    static string lastSig;

    static long NowMs() { return DateTime.UtcNow.Ticks / 10000; }

    sealed class GroupInfo {
      public string key;
      public string exe;
      public string title;
      public List<WinInfo> windows = new List<WinInfo>();
      public bool active;
      public bool attention;
      public bool allMinimized;
    }

    static List<GroupInfo> GetGroups() {
      var wins = DockApi.GetWindows(IntPtr.Zero);
      var fg = DockApi.Foreground();
      var now = NowMs();
      var map = new Dictionary<string, GroupInfo>();

      foreach (var w in wins) {
        var hk = w.Handle.ToString();
        string prev;
        if (titleSeen.TryGetValue(hk, out prev) && prev != w.Title && w.Handle != fg) {
          attention[hk] = now + (cfg.AttentionSec * 1000);
        }
        titleSeen[hk] = w.Title;

        var key = string.IsNullOrEmpty(w.ExePath) ? "class:" + w.Class : w.ExePath.ToLowerInvariant();
        GroupInfo g;
        if (!map.TryGetValue(key, out g)) {
          g = new GroupInfo();
          g.key = key;
          g.exe = w.ExePath;
          g.title = w.Title;
          map[key] = g;
          if (!groupSeq.ContainsKey(key)) {
            groupSeq[key] = groupOrder.Count;
            groupOrder.Add(key);
          }
        }
        g.windows.Add(w);
      }

      var keys = new List<string>(map.Keys);
      keys.Sort(delegate(string a, string b) {
        int sa, sb;
        groupSeq.TryGetValue(a, out sa);
        groupSeq.TryGetValue(b, out sb);
        return sa.CompareTo(sb);
      });

      var groups = new List<GroupInfo>();
      foreach (var k in keys) {
        var g = map[k];
        var active = false;
        var attn = false;
        var min = true;
        foreach (var w in g.windows) {
          if (w.Handle == fg) active = true;
          if (!w.Minimized) min = false;
          long until;
          if (attention.TryGetValue(w.Handle.ToString(), out until) && until > now) attn = true;
        }
        g.active = active;
        g.attention = attn;
        g.allMinimized = min;
        groups.Add(g);
      }
      return groups;
    }
  }
}