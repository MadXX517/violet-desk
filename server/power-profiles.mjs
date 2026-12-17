// Power-plan display profiles.
//
// Windows exposes the active power scheme as a GUID plus a friendly name.
// Most machines are fine with Windows' generic names, but some vendors ship
// custom plans whose names are missing/indirect or want their own labels.
// Vendor profiles are data-only, matched by SMBIOS vendor strings, and never
// affect the product branding. Users can override any GUID through
// config.powerModes.

export const STANDARD_POWER_MODES = {
  '381b4222-f694-41f0-9685-ff5bb260df2e': { id: 'balanced', label: 'Balanced' },
  '8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c': { id: 'performance', label: 'High performance' },
  'a1841308-3541-4fab-bc81-f71556f20b4a': { id: 'saver', label: 'Power saver' },
  'e9a42b02-d5df-448d-aa00-03f14749eb61': { id: 'performance', label: 'Ultimate performance' },
};

// Built-in profiles are intentionally small hardware data tables. Add new
// vendors here or override labels per machine with config.powerModes.
export const VENDOR_POWER_PROFILES = [
  {
    id: 'lenovo-legion',
    name: 'Lenovo Legion power plans',
    matchVendor: /lenovo|legion/i,
    modes: {
      '16edbccd-dee9-4ec4-ace5-2f0b5f2a8975': { id: 'saver', label: '安静模式' },
      '85d583c5-cf2e-4197-80fd-3789a227a72c': { id: 'balanced', label: '均衡模式' },
      '52521609-efc9-4268-b9ba-67dea73f18b2': { id: 'performance', label: '野兽模式' },
      '587d380f-60e4-8729-8b42-b40f65eae0ff': { id: 'custom', label: '自定义模式' },
    },
  },
];

function classifyLabel(label) {
  const text = String(label || '').toLowerCase();
  if (/saver|power save|节能|省电/.test(text)) return 'saver';
  if (/high performance|ultimate|performance|高性能|卓越性能|野兽/.test(text)) return 'performance';
  if (/balanced|平衡|均衡/.test(text)) return 'balanced';
  return label ? 'custom' : 'unknown';
}

function overrideFor(overrides, guid) {
  if (!overrides || typeof overrides !== 'object' || !guid) return null;
  for (const [key, value] of Object.entries(overrides)) {
    if (String(key).toLowerCase() === guid) return value;
  }
  return null;
}

function normalizeMode(value, fallbackLabel, guid) {
  if (typeof value === 'string') {
    const label = value.trim();
    return { id: classifyLabel(label), label: label || fallbackLabel || null, guid: guid || null };
  }
  if (value && typeof value === 'object') {
    const label = typeof value.label === 'string' && value.label.trim()
      ? value.label.trim()
      : fallbackLabel || null;
    return {
      id: typeof value.id === 'string' && value.id.trim() ? value.id.trim() : classifyLabel(label),
      label,
      guid: guid || null,
    };
  }
  return null;
}

/**
 * Resolve the displayed power mode.
 *
 * Precedence:
 *   1. config.powerModes[<GUID>]           (per-user override, label or {id,label})
 *   2. built-in vendor profile for this PC (matched by SMBIOS vendor)
 *   3. standard Windows power-plan GUID   (generic id + actual friendly name)
 *   4. heuristic classification from the friendly name
 */
export function resolvePowerMode({ guid: rawGuid, label: rawLabel, vendor, overrides }) {
  const guid = String(rawGuid || '').toLowerCase();
  const friendly = String(rawLabel || '').trim() || null;

  const custom = normalizeMode(overrideFor(overrides, guid), friendly, guid);
  if (custom) return custom;

  const vendorText = String(vendor || '');
  const profile = VENDOR_POWER_PROFILES.find((item) => item.matchVendor.test(vendorText));
  if (profile && guid && profile.modes[guid]) {
    const mode = profile.modes[guid];
    return { id: mode.id, label: mode.label, guid };
  }

  if (guid && STANDARD_POWER_MODES[guid]) {
    const mode = STANDARD_POWER_MODES[guid];
    return { id: mode.id, label: friendly || mode.label, guid };
  }

  return {
    id: classifyLabel(friendly),
    label: friendly,
    guid: guid || null,
  };
}
