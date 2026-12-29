"""Lucide (ISC) simge düğümlerini WPF Geometry kaynaklarına çevirir.
Kullanım: python3 tools/icons.py <lucide-static/icon-nodes.json> src/PcDoctor.App/Themes/Icons.xaml"""
import json, re, sys

SRC, OUT = sys.argv[1], sys.argv[2]
NODES = json.load(open(SRC, encoding="utf-8"))
MAP = {
 "Dashboard":"layout-dashboard","Cpu":"cpu","Health":"heart-pulse","Diagnostics":"stethoscope","Cleanup":"brush-cleaning",
 "Gauge":"gauge","ShieldCheck":"shield-check","HardDrive":"hard-drive","Gamepad":"gamepad-2","Network":"network",
 "Report":"file-text","Settings":"settings","Info":"info","Chip":"microchip","Activity":"activity","Play":"play","Stop":"square",
 "Trash":"trash","Folder":"folder","FolderOpen":"folder-open","File":"file","Search":"search","Refresh":"refresh-cw",
 "Download":"download","Upload":"upload","Check":"check","Close":"x","Warning":"triangle-exclamation-point","Critical":"circle-exclamation-point",
 "Success":"circle-check","Error":"circle-x","Thermometer":"thermometer","Fan":"fan","Memory":"memory-stick","Monitor":"monitor",
 "Clock":"clock","Bell":"bell","Power":"power","Rocket":"rocket","Wrench":"wrench","Scan":"scan-line","Shield":"shield",
 "ShieldAlert":"shield-exclamation-point","Lock":"lock","Globe":"globe","Wifi":"wifi","Zap":"zap","Undo":"undo-2","External":"external-link",
 "Copy":"copy","Archive":"archive","List":"list","Chart":"chart-line","App":"app-window","Puzzle":"puzzle","Calendar":"calendar-clock",
 "Minus":"minus","Maximize":"maximize-2","Restore":"minimize-2","Mini":"picture-in-picture-2","ChevronRight":"chevron-right",
 "ChevronDown":"chevron-down","Plug":"plug","Battery":"battery","ArchiveRestore":"archive-arrow-up","Fingerprint":"fingerprint-pattern",
 "Timer":"timer","Package":"package","Database":"database","Eye":"eye","Save":"save","Admin":"user-cog","Sliders":"sliders-horizontal",
 "Files":"files","Clipboard":"clipboard-list",
}

def f(v): return ("%.4f" % float(v)).rstrip("0").rstrip(".")

def conv(tag, a):
    if tag == "path": return a["d"]
    if tag == "circle" or tag == "ellipse":
        cx, cy = float(a["cx"]), float(a["cy"]); rx = float(a.get("r", a.get("rx", 0))); ry = float(a.get("r", a.get("ry", 0)))
        return f"M{f(cx-rx)},{f(cy)} A{f(rx)},{f(ry)} 0 1 1 {f(cx+rx)},{f(cy)} A{f(rx)},{f(ry)} 0 1 1 {f(cx-rx)},{f(cy)} Z"
    if tag == "line": return f"M{a['x1']},{a['y1']} L{a['x2']},{a['y2']}"
    if tag in ("polyline", "polygon"):
        p = a["points"].replace(",", " ").split(); pts = [f"{p[i]},{p[i+1]}" for i in range(0, len(p), 2)]
        return "M" + " L".join(pts) + (" Z" if tag == "polygon" else "")
    if tag == "rect":
        x, y, w, h = (float(a.get(k, 0)) for k in ("x", "y", "width", "height")); r = float(a.get("rx", a.get("ry", 0)))
        if r == 0: return f"M{f(x)},{f(y)} h{f(w)} v{f(h)} h{f(-w)} Z"
        A = f"A{f(r)},{f(r)} 0 0 1 "
        return (f"M{f(x+r)},{f(y)} L{f(x+w-r)},{f(y)} {A}{f(x+w)},{f(y+r)} L{f(x+w)},{f(y+h-r)} {A}{f(x+w-r)},{f(y+h)} "
                f"L{f(x+r)},{f(y+h)} {A}{f(x)},{f(y+h-r)} L{f(x)},{f(y+r)} {A}{f(x+r)},{f(y)} Z")
    raise ValueError(tag)

NUM = r"[-+]?(?:\d*\.\d+|\d+\.?)(?:e[-+]?\d+)?"

def absolute_start(d):
    """'m' ile başlayan yolda ilk nokta mutlak yapılır; ardındaki örtük noktalar göreli çizgi (l) olarak kalır."""
    if d[0] != "m": return d
    m = re.match(rf"m\s*({NUM})[\s,]*({NUM})[\s,]*", d)
    rest = d[m.end():]
    return f"M{m[1]},{m[2]} " + ("l" + rest if rest and re.match(r"[-+.\d]", rest) else rest)

lines = ['<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">',
         '  <!-- tools/icons.py ile üretilir. Kaynak: Lucide (ISC lisansı). Elle düzenlemeyin. -->']
for key, name in MAP.items():
    # Her alt yolun ilk komutu mutlak hale gelsin ki birleştirince kayma olmasın.
    parts = []
    for tag, attrs in NODES[name]:
        d = conv(tag, attrs).strip()
        parts.append(absolute_start(d))
    lines.append(f'  <Geometry x:Key="Icon.{key}">{" ".join(parts)}</Geometry>')
lines.append("</ResourceDictionary>")
open(OUT, "w", encoding="utf-8").write("\n".join(lines) + "\n")
print(len(MAP), "simge")
