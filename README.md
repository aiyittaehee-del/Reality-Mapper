# Project Reality Mapper (학교 과제용 경량 프로토타입)

Samsung Galaxy S25 Edge (`SM-S937N`)로 현실 방을 스캔(1~3장)하고, Python(`YOLO-seg + Open3D`)으로 분석한 뒤 Unity 6에서 Low Poly 3D 방으로 자동 재구성하는 프로토타입입니다.

| 입력: 실제 교실 사진 | 출력: 자동 생성된 Unity 방 |
| :---: | :---: |
| ![실제 교실](Docs/submission/img/photo_2.webp) | ![Unity Low Poly 방](Docs/submission/img/unity_room_crop.webp) |

사진 3장에서 책상 3개, 모니터 4개, 의자 3개, 벽걸이 TV 1개를 찾아 배치했습니다. 분석 과정은 [4. 분석 강화](#4-분석-강화-실측-교실-스캔-기준), 인식 결과 이미지는 `Data/Processed/`에 있습니다.

## 처음 받는 사람을 위한 빠른 시작
1. 이 페이지의 **Code > Download ZIP**으로 받아 압축을 풉니다 (또는 `git clone`).
2. **결과만 보기:** Unity Hub에서 `Unity_Project`를 `6000.0.84f1`로 열고, 메뉴 `RealityMapper > Setup RoomMapper Prototype & LowPoly Prefabs` → Play.
   교실 스캔 결과(`Data/Maps/s25_room_..._scene.json`)가 자동으로 열립니다.
3. **분석 다시 돌리기:** Python 3.11에서 `pip install -r AI_Pipeline/requirements.txt` 후 `AI_Pipeline/run_sample_pipeline.bat`.
4. **직접 스캔하기:** `Build/RealityMapperScanner.apk`를 ARCore 깊이를 지원하는 Android 폰에 설치합니다 (아래 3번).

## 폴더 구조
- `Unity_Project/` : Unity 6 (`6000.0.84f1`) 프로젝트 (`02_RoomMapper` 3D 뷰어 + `01_ARScanner` 폰 앱)
- `AI_Pipeline/` : Python 3.11 분석 파이프라인 (`YOLO11n-seg` + `Open3D`), 폰 연결 서버
- `Build/RealityMapperScanner.apk` : 폰에 설치하는 스캐너 앱 (Android 10 이상, ARM64)
- `Data/` : 스캔 원본(`RawScans/`), 결과 JSON(`Maps/`), 인식 확인 이미지(`Processed/`)
- `Docs/` : JSON 스키마, 좌표계 규약, 기획서, 제출용 보고서 페이지(`submission/index.html`)

## 1. Unity RoomMapper 실행하기
1. **Unity Hub**에서 `Add` → `Add project from disk` → `Unity_Project` 선택 (`Unity 6000.0.84f1`로 열기).
2. 상단 메뉴에서 **`RealityMapper > Setup RoomMapper Prototype & LowPoly Prefabs`** 클릭.
   - Low Poly 가구 프리팹(의자, 책상, 모니터, TV, 침대, 소파, 화분, 기타 상자)과 `02_RoomMapper.unity` 씬이 자동 생성됩니다.
3. **Play (▶)** 버튼을 누르면 `Data/Maps`의 가장 최근 스캔(없으면 `sample_room_scene.json`)을 읽어 가구와 방이 자동 배치됩니다.
   - **우클릭 드래그:** 시점 회전 / **WASD + Q/E:** 이동 / **스크롤:** 줌 / **`R` 키:** JSON 실시간 리로드

## 2. Python AI 파이프라인 실행하기 (Python 3.11)
```bash
cd AI_Pipeline
pip install -r requirements.txt

# 1) 스캔 폴더 분석 -> scene.json 생성
python src/run_pipeline.py --scan ../Data/RawScans/sample_room_01 --out ../Data/Maps/my_room_scene.json

# 2) 폰 연결 서버 실행 (앱 설치 페이지 + 스캔 수신)
python src/run_pipeline.py --serve --port 8000
```

## 3. 케이블 없이 폰으로 스캔하기
USB 연결 대신 앱(APK)을 폰에서 직접 내려받아 설치합니다.

1. PC에서 `AI_Pipeline/run_upload_server.bat` 실행 (방화벽 창이 뜨면 허용) 후 `http://localhost:8000` 열기.
2. 폰 카메라로 화면의 QR을 찍고 **앱 내려받기** → 설치.
   - 설치가 막히면 `설정 > 보안 및 개인정보 보호 > 보안 위험 자동 차단`을 잠시 끄고, 설치 후 다시 켭니다.
3. 같은 페이지에서 **앱 열고 연결** (PC 주소 자동 입력).
4. 폰을 20~30cm 천천히 움직인 뒤 `CAPTURE` 1~3번 → `UPLOAD`.
5. Unity `02_RoomMapper` 씬에서 Play (실행 중이면 `R`).

**QR 페이지가 폰에서 안 열리면** (PC와 폰의 네트워크가 다르거나 방화벽에 막힘):
- 설치: `Build/RealityMapperScanner.apk`를 카카오톡·구글 드라이브 등으로 폰에 보내 설치.
- 전송: 앱에서 `ZIP` → PC로 공유 → `http://localhost:8000`의 **ZIP 분석**에 업로드.

앱을 고친 뒤에는 Unity를 닫고 `build_apk.bat`을 실행하면 APK가 다시 만들어집니다.
서버에는 로그인이 없으므로 스캔할 때만 켜 두세요.

## 4. 분석 강화 (실측 교실 스캔 기준)
YOLO(COCO)에는 '책상'이 없고 모니터를 chair/laptop으로 자주 틀리므로, 깊이 점군의 3D 정보로 보정합니다.

| 단계 | 내용 |
| :--- | :--- |
| 벽 정렬 | 벽면 방향을 찾아 장면을 Unity X/Z축에 맞춤, 가구 방향을 벽과 평행하게 스냅 |
| 바닥·천장 | 수평면 높이 분포로 추정 (바닥이 조금만 보여도 동작), 천장 높이 → 방 높이 |
| 책상 | 책상 높이의 평평한 면을 찾거나, 모니터가 책상 높이에 있으면 그 아래 책상을 추론 |
| 라벨 보정 | 책상 높이의 tv/laptop → `monitor`, 화면과 겹친 chair 제거, 벽걸이 TV는 벽에 붙임 |
| 크기·방향 | 마스크 가장자리의 배경 깊이 제거, 회전 사각형으로 크기·방향 추정, 가려진 의자도 바닥까지 |
| 중복 제거 | 프레임 간 같은 물체 병합 (화면류는 tv/monitor/laptop을 하나로) |
| 의자 | 가까운 책상을 바라보게 돌리고, 책상과 겹치면 밖으로 밀어냄 |

분석할 때마다 `Data/Processed/<scan_id>/`에 확인용 이미지가 생깁니다.
`frame_XXXX.jpg`는 사진별 인식과 보정 내역, `top_view.png`는 위에서 본 배치입니다. ZIP 분석 결과 페이지에서도 바로 보입니다.

**Unity 반영:** 코드를 갱신한 뒤 Unity에서 `RealityMapper > Setup RoomMapper Prototype & LowPoly Prefabs`를 한 번 다시 실행하세요(`desk`, `monitor` 모델 추가).
`RealityMapper > Save Room Preview PNG`를 누르면 보고서용 렌더 이미지가 `Data/Processed/`에 저장됩니다.

**촬영 팁:** ARCore 깊이는 4~5m를 넘으면 1m 이상 흔들립니다. 가구에서 1~4m 거리에서 찍고, 사진마다 바닥이 조금 보이게 하세요.
