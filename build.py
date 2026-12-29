#!/usr/bin/env python3
"""PC Doctor'u yayımlar, taşınabilir zip ve PC-Doctor-Setup.exe üretir. Windows, Linux ve GitHub Actions'ta çalışır.

    python build.py            # yayımla + zip + kurulum
    python build.py --no-installer
Gerekenler: .NET 10 SDK, NSIS 3 (makensis), Python 3.9+
"""
import argparse, hashlib, os, re, shutil, subprocess, sys, zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent
OUT, APP = ROOT / "dist", ROOT / "dist" / "PC-Doctor"


def run(*cmd, cwd=ROOT):
    print("›", *cmd, flush=True)
    subprocess.run([str(c) for c in cmd], cwd=cwd, check=True)


def nsis_path(p): return str(p).replace("/", "\\")


def write_file_list(target: Path):
    """Kurulum ve kaldırma aynı listeyi kullanır; kaldırıcı listede olmayan dosyayı silmez."""
    files = sorted(p.relative_to(APP) for p in APP.rglob("*") if p.is_file())
    folders = sorted({p.parent for p in files}, key=lambda p: (len(p.parts), str(p)))
    out = ["!macro InstallFiles"]
    for d in folders:
        out.append(f'  SetOutPath "$INSTDIR{"" if str(d) == "." else chr(92) + nsis_path(d)}"')
        out += [f'  File "{(APP / f) if os.name != "nt" else nsis_path(APP / f)}"' for f in files if f.parent == d]
    out += ["!macroend", "!macro RemoveFiles"]
    out += [f'  Delete "$INSTDIR\\{nsis_path(f)}"' for f in files]
    out += [f'  RMDir "$INSTDIR\\{nsis_path(d)}"' for d in reversed(folders) if str(d) != "."]
    out.append("!macroend")
    target.write_text("\n".join(out) + "\n", encoding="utf-8-sig")


def makensis():
    for c in ("makensis", r"C:\Program Files (x86)\NSIS\makensis.exe", r"C:\Program Files\NSIS\makensis.exe"):
        if found := shutil.which(c): return found
    sys.exit("makensis bulunamadı. NSIS 3'ü kur: https://nsis.sourceforge.io")


def main():
    ap = argparse.ArgumentParser(); ap.add_argument("--no-installer", action="store_true"); a = ap.parse_args()
    version = re.search(r"<Version>([^<]+)", (ROOT / "Directory.Build.props").read_text(encoding="utf-8"))[1]
    shutil.rmtree(OUT, ignore_errors=True); OUT.mkdir()
    run("dotnet", "publish", "src/PcDoctor.App/PcDoctor.App.csproj", "-c", "Release", "-r", "win-x64", "--self-contained", "true", "-p:PublishReadyToRun=true", "-o", APP)

    portable = OUT / "PC-Doctor-Portable.zip"
    with zipfile.ZipFile(portable, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for f in sorted(APP.rglob("*")):
            if f.is_file(): z.write(f, Path("PC-Doctor") / f.relative_to(APP))
    made = [portable]

    if not a.no_installer:
        (ROOT / "obj").mkdir(exist_ok=True)
        listing, setup = ROOT / "obj" / "files.nsh", OUT / "PC-Doctor-Setup.exe"
        write_file_list(listing)
        dash = "/" if os.name == "nt" else "-"
        run(makensis(), f"{dash}V2", f"{dash}INPUTCHARSET", "UTF8", f"{dash}DVERSION={version}", f"{dash}DOUTFILE={setup}", f"{dash}DFILES={listing}", "PC-Doctor.nsi", cwd=ROOT / "installer")
        made.append(setup)

    lines = [f"{hashlib.sha256(p.read_bytes()).hexdigest()}  {p.name}" for p in made]
    (OUT / "SHA256SUMS.txt").write_text("\n".join(lines) + "\n", encoding="utf-8")
    for p in made: print(f"✔ {p.relative_to(ROOT)}  {p.stat().st_size / 1e6:.1f} MB")


if __name__ == "__main__": main()
