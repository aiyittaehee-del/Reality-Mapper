# M3 Android AR Scanner 가이드 (Samsung Galaxy S25 Edge / SM-S937N)

> **변경됨:** USB 케이블 없이 설치·스캔합니다. [README 3번](../README.md)을 따르세요. 아래는 기존 USB 방식 기록입니다.

## 0. 주의사항: C 드라이브 디스크 용량 확인!
현재 PC의 **C 드라이브 여유 공간이 약 4.6 GB**입니다.  
Unity Hub에서 `Android Build Support (Android SDK & NDK Tools, OpenJDK)`를 설치하면 **약 4~6 GB**가 필요하므로, 아래 둘 중 하나를 먼저 진행하세요:
1. **C 드라이브 임시 파일/불필요한 파일 정리**로 **최소 8~10 GB 이상** 확보 후 Unity Hub → Installs → `6000.0.84f1` → `Add Modules` → `Android Build Support` (+ 하위 `OpenJDK`, `Android SDK & NDK Tools`) 체크하여 설치.
2. 또는 Unity Hub 설정(`Installs Location`)을 **D 드라이브(`D:\UnityEditors`)**로 옮겨 `6000.0.84f1` + Android 모듈을 설치.

---

## 1. Unity 6 프로젝트에서 M3 스캐너 활성화 & 빌드 순서
1. Unity Hub에서 `Unity_Project`를 엽니다.
2. 상단 메뉴 **`RealityMapper > M3 > 1. Enable ARFoundation 6 & ARCore Packages`** 클릭.
   - `com.unity.xr.arfoundation (6.0.8)`, `com.unity.xr.arcore (6.0.8)`, `com.unity.xr.management (4.5.0)` 추가 및 `AR_FOUNDATION_READY` 심볼 자동 등록.
3. 패키지 다운로드 및 컴파일이 끝나면, 상단 메뉴 **`RealityMapper > M3 > 2. Build 01_ARScanner Scene & Configure Android (SM-S937N)`** 클릭.
   - `Assets/Scenes/01_ARScanner.unity` 자동 생성 및 `SM-S937N`용 Android Player Settings(`API 29+`, `IL2CPP`, `ARM64`, `LandscapeLeft`, `OpenGLES3`) 자동 세팅.
4. **(중요 1회 체크)** `Edit > Project Settings > XR Plug-in Management` → **Android 탭** → **`Google ARCore`** 체크.
5. `File > Build Profiles`에서 **Android** 선택 → Galaxy S25 Edge(`SM-S937N`, USB 디버깅 ON) 연결 후 **Build And Run**.

---

## 2. Wi-Fi 업로드 서버 실행 & 방 스캔 방법
1. PC에서 [run_upload_server.bat](../AI_Pipeline/run_upload_server.bat) 실행 (포트 `8000`).
   - Windows 방화벽 팝업이 뜨면 **개인 네트워크(Wi-Fi)** 허용을 눌러주세요.
   - PC IP 확인: `ipconfig`의 IPv4 주소 (예: `192.168.0.15`).
2. `SM-S937N`과 PC가 **같은 Wi-Fi**에 연결된 상태에서 앱 실행:
   - 하단 입력창에 `http://<PC_IP>:8000` 입력.
   - 방 바닥과 가구가 보이도록 **스마트폰을 좌우/앞뒤로 20~30cm 천천히 움직인 뒤** **`CAPTURE`** 버튼으로 1~3컷 촬영.
   - **`UPLOAD`** 버튼을 누르면 PC `Data/RawScans/`에 저장된 후 자동으로 `YOLO11n-seg + Open3D` 분석이 돌아가고 `Data/Maps/<scan_id>_scene.json`이 생성됩니다!
3. Unity `02_RoomMapper.unity`에서 `SceneJsonLoader`의 `jsonPath`를 생성된 파일로 지정하면 Low Poly 방이 완성됩니다.
