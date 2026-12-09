"""Cable-free phone link: APK download page (QR), scan upload, and ZIP import."""

import html
import io
import json
import re
import socket
import threading
import zipfile
from pathlib import Path
from typing import Callable, Dict, List
from urllib.parse import quote

import cv2

MAX_UPLOAD_BYTES = 200 * 1024 * 1024
SCAN_FILE = re.compile(r"(rgb|depth)_\d{4}\.(jpg|jpeg|png)")


def lan_ip() -> str:
    """Address of the network card used for outgoing traffic (sends no packet)."""
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as s:
        try:
            s.connect(("192.0.2.1", 9))
            return s.getsockname()[0]
        except OSError:
            return "127.0.0.1"


def make_qr_png(text: str) -> bytes:
    qr = cv2.QRCodeEncoder_create().encode(text)
    qr = cv2.copyMakeBorder(qr, 4, 4, 4, 4, cv2.BORDER_CONSTANT, value=255)
    qr = cv2.resize(qr, None, fx=8, fy=8, interpolation=cv2.INTER_NEAREST)
    return cv2.imencode(".png", qr)[1].tobytes()


def read_scan_zip(data: bytes) -> Dict[str, bytes]:
    """Extracts only known scan files, by bare name, so a ZIP cannot write elsewhere."""
    out: Dict[str, bytes] = {}
    total = 0
    with zipfile.ZipFile(io.BytesIO(data)) as zf:
        for info in zf.infolist():
            name = Path(info.filename.replace("\\", "/")).name
            if name != "frames_meta.json" and not SCAN_FILE.fullmatch(name):
                continue
            total += info.file_size
            if total > MAX_UPLOAD_BYTES:
                raise ValueError("ZIP is too large")
            out[name] = zf.read(info)
    return out


PAGE = """<!doctype html><html lang="ko"><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1"><title>Reality Mapper</title>
<style>body{font-family:system-ui,sans-serif;max-width:640px;margin:0 auto;padding:20px;line-height:1.6;color:#1c2430}
h1{font-size:1.4rem}h2{font-size:1.05rem;margin:1.8rem 0 .4rem}
.btn{display:inline-block;background:#1f6fd1;color:#fff;padding:12px 18px;border-radius:8px;text-decoration:none;border:0;font:inherit}
img{width:220px;image-rendering:pixelated}small{color:#556}code{word-break:break-all}</style>
<h1>Reality Mapper: 폰 연결</h1>
<p>폰 카메라로 QR을 찍어 이 페이지를 폰에서 여세요.</p><img src="/qr.png" alt="접속 QR"><br><code>__URL__</code>
<h2>1. 앱 설치</h2>__APK__
<p><small>브라우저에서 "출처를 알 수 없는 앱" 설치를 허용해야 합니다.
막히면 설정 &gt; 보안 및 개인정보 보호 &gt; 보안 위험 자동 차단을 잠시 끄고, 설치 후 다시 켜세요.</small></p>
<h2>2. 앱에 PC 주소 넣기</h2>
<a class="btn" href="realitymapper://connect?url=__URLQ__">앱 열고 연결</a>
<h2>3. 스캔</h2><p>폰을 20~30cm 천천히 움직인 뒤 CAPTURE 1~3번, 그다음 UPLOAD.</p>
<h2>폰이 PC에 접속되지 않을 때</h2>
<p>앱에서 ZIP을 눌러 카카오톡 등으로 PC에 보낸 뒤, PC에서 그 파일을 여기에 올리세요.</p>
<form method="post" action="/upload_zip" enctype="multipart/form-data">
<input type="file" name="file" accept=".zip" required> <button class="btn">ZIP 분석</button></form>
<h2>완성된 방</h2><ul>__MAPS__</ul></html>"""


def create_app(data_root: Path, apk_path: Path, public_url: str, process: Callable[[str, str], dict]):
    from fastapi import FastAPI, File, Form, HTTPException, UploadFile
    from fastapi.responses import FileResponse, HTMLResponse, Response

    app = FastAPI(title="Reality Mapper AI Server")
    lock = threading.Lock()  # one analysis at a time

    def read_limited(uf) -> bytes:
        data = uf.file.read(MAX_UPLOAD_BYTES + 1)
        if len(data) > MAX_UPLOAD_BYTES:
            raise HTTPException(413, "File is too large")
        return data

    def save_and_process(scan_id: str, files: Dict[str, bytes]) -> dict:
        if not re.fullmatch(r"[A-Za-z0-9_-]{1,80}", scan_id):
            raise HTTPException(400, "Invalid scan_id")
        if "frames_meta.json" not in files or len(files) < 3:
            raise HTTPException(400, "Scan needs frames_meta.json plus RGB and depth images")
        raw_dir = data_root / "RawScans" / scan_id
        out_json = data_root / "Maps" / f"{scan_id}_scene.json"
        with lock:
            raw_dir.mkdir(parents=True, exist_ok=True)
            for name, data in files.items():
                (raw_dir / name).write_bytes(data)
            scene = process(str(raw_dir), str(out_json))
        return {"status": "ok", "output": out_json.name, "scene": scene}

    # Plain `def` handlers run in a worker thread, so analysis does not freeze the page.
    @app.post("/upload_scan")
    def upload_scan(
        scan_id: str = Form(...),
        frames_meta: UploadFile = File(...),
        files: List[UploadFile] = File(...),
    ):
        payload = {"frames_meta.json": read_limited(frames_meta)}
        for uf in files:
            name = uf.filename or ""
            if not SCAN_FILE.fullmatch(name):
                raise HTTPException(400, f"Unexpected file name: {name}")
            payload[name] = read_limited(uf)
        return save_and_process(scan_id, payload)

    @app.post("/upload_zip", response_class=HTMLResponse)
    def upload_zip(file: UploadFile = File(...)):
        try:
            files = read_scan_zip(read_limited(file))
            scan_id = str(json.loads(files["frames_meta.json"])["scan_id"])
        except (zipfile.BadZipFile, KeyError, TypeError, ValueError):
            raise HTTPException(400, "Not a Reality Mapper scan ZIP")
        result = save_and_process(scan_id, files)
        counts: Dict[str, int] = {}
        for o in result["scene"]["objects"]:
            counts[o["label"]] = counts.get(o["label"], 0) + 1
        found = ", ".join(f"{k} {v}" for k, v in sorted(counts.items())) or "없음"
        sid = html.escape(scan_id)
        frames = sorted((data_root / "Processed" / scan_id).glob("frame_*.jpg"))
        imgs = "".join(f'<img src="/processed/{sid}/{p.name}" style="width:100%">' for p in frames)
        return (f'<meta charset="utf-8"><body style="font-family:sans-serif;max-width:900px;margin:auto">'
                f'<p>완료: {html.escape(result["output"])} ({found})</p>'
                '<p>Unity에서 Play 또는 R 키를 누르세요. <a href="/">돌아가기</a></p>'
                f'<h3>위에서 본 배치</h3><img src="/processed/{sid}/top_view.png" style="max-width:100%">'
                f'<h3>사진별 인식 결과</h3>{imgs}</body>')

    @app.get("/processed/{scan_id}/{name}")
    def processed(scan_id: str, name: str):
        if not re.fullmatch(r"[A-Za-z0-9_-]{1,80}", scan_id) or not re.fullmatch(r"(frame_\d{4}\.jpg|top_view\.png)", name):
            raise HTTPException(404)
        path = data_root / "Processed" / scan_id / name
        if not path.exists():
            raise HTTPException(404)
        return FileResponse(path)

    @app.get("/", response_class=HTMLResponse)
    def index():
        if apk_path.exists():
            mb = apk_path.stat().st_size / 1e6
            apk = f'<a class="btn" href="/RealityMapperScanner.apk">앱 내려받기 ({mb:.0f} MB)</a>'
        else:
            apk = "<p>APK가 없습니다. PC에서 build_apk.bat을 먼저 실행하세요.</p>"
        maps = sorted((data_root / "Maps").glob("*_scene.json"), key=lambda p: p.stat().st_mtime, reverse=True)
        items = "".join(f"<li>{html.escape(p.name)}</li>" for p in maps[:10])
        return (PAGE.replace("__URLQ__", quote(public_url, safe="")).replace("__URL__", html.escape(public_url))
                .replace("__APK__", apk).replace("__MAPS__", items))

    @app.get("/qr.png")
    def qr():
        return Response(make_qr_png(public_url), media_type="image/png")

    @app.get("/RealityMapperScanner.apk")
    def apk():
        if not apk_path.exists():
            raise HTTPException(404, "APK not built")
        return FileResponse(apk_path, media_type="application/vnd.android.package-archive", filename=apk_path.name)

    return app
