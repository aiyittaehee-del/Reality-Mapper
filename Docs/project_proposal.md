# Project Reality Mapper 기획서

## 1. 프로젝트 개요
* **프로젝트명:** Project Reality Mapper (현실 공간 스캔 기반 Low Poly 3D 자동 재구성 프로토타입)
* **개발 목적:** 스마트폰(Android)으로 현실의 방을 촬영·스캔하면, AI가 공간 구조와 주요 가구를 인식·계측한 뒤 Unity에서 **사전 제작된 Low Poly 대표 3D 모델**을 자동 배치해 현실과 유사한 가상 공간을 생성하는 파이프라인 구축
* **핵심 차별점:** 무거운 3D 메쉬 복원(Mesh Reconstruction / NeRF 등) 대신 **객체 의미론적 인식(Semantic Segmentation) + 깊이 기반 3D 좌표/크기 추정 + 대표 Low Poly 프리팹 매핑** 방식을 채택하여, 경량 PC 환경에서도 빠르고 깔끔한 3D 공간 재구성을 달성

---

## 2. 타겟 환경 및 기술 스택
| 구분 | 기술 및 환경 | 선정 사유 |
| :--- | :--- | :--- |
| **모바일 스캐너** | Unity 6 (`6000.0.84f1`), AR Foundation 6.0.8, Google ARCore XR Plugin 6.0.8, ARCore Depth API | **Samsung Galaxy S25 Edge (`SM-S937N`)**의 공식 ARCore Depth API 지원을 활용해 실측 미터(`m`) 단위 깊이 정보 획득 |
| **AI & 3D 분석** | Python 3.11, PyTorch(CPU), Ultralytics `YOLO11n-seg`, OpenCV, Open3D | 내장 GPU 환경에서도 빠른 추론이 가능한 경량 인스턴스 세그멘테이션(`YOLO11n-seg`) 및 포인트 클라우드 노이즈 제거/방향 추정 |
| **데이터 통신** | JSON (`scene_schema_v1`), 16-bit PNG Depth, FastAPI / Uvicorn | 로컬 Wi-Fi HTTP 업로드를 통한 간편한 촬영→분석→재구성 연동 |
| **3D 재구성 뷰어** | Unity 6 (`02_RoomMapper.unity`), Low Poly Prefab Catalog | JSON 파싱만으로 바닥·벽 및 가구 6종 자동 스폰 및 3D 탐색 지원 |

---

## 3. 시스템 아키텍처 및 데이터 흐름
```text
[1단계: 모바일 AR 스캔 (Galaxy S25 Edge)]
  • 방 내부 1~3컷 스냅샷 촬영 (CAPTURE)
  • 출력: RGB(.jpg) + 16-bit mm Depth(.png) + Camera Intrinsics/Pose(frames_meta.json)
        │
        ▼ (로컬 Wi-Fi HTTP POST /upload_scan)
[2단계: AI & 3D 공간 분석 (Python FastAPI + YOLO11n-seg + Open3D)]
  • 2D 객체 검출 및 픽셀 마스크 추출 (chair, dining table, bed, couch, tv, potted plant)
  • Depth 역투영 + Unity 왼손 좌표계 변환 + 아웃라이어 제거 + 다중 프레임 중복 병합
  • 출력: Data/Maps/<scan_id>_scene.json
        │
        ▼
[3단계: 가상 공간 재구성 (Unity 6 RoomMapper)]
  • room_bounds 기반 직사각형 방(바닥 + 벽 4면) 생성
  • PrefabCatalog 매핑 및 추정 크기(W×H×D)·회전(Yaw) 비례 배치
```

---

## 4. 핵심 기능 설계
1. **키프레임 기반 경량 AR 스캔 (`01_ARScanner`)**
   * 연속 영상 저장으로 인한 발열·중복 오차를 막기 위해 정지 컷(1~3장) 스냅샷 방식 채택
   * 가로 모드(`LandscapeLeft`) 고정으로 센서 이미지와 카메라 내·외부 파라미터 일치 보장
2. **가벼운 가구 중심 3D 추론 (`AI_Pipeline`)**
   * 추가 학습 없이 COCO 기본 실내 가구 6종(`chair`, `dining table`, `bed`, `couch`, `tv`, `potted plant`) 타겟팅
   * Open3D 통계적 아웃라이어 제거 및 XZ 평면 주성분 분석(PCA)을 통한 가구 회전각(`yaw_deg`) 추정
   * 동일 클래스·근접 거리(`0.85m` 이내) 객체 자동 병합
3. **Low Poly 3D 자동 맵핑 (`02_RoomMapper`)**
   * `PrefabCatalog`(`ScriptableObject`)를 통해 라벨별 Low Poly 프리팹과 기준 크기를 관리하고, 실측 크기에 비례해 자동 스케일 배치
   * 플레이 중 `R` 키 핫 리로드 및 마우스/WASD 자유 탐색 카메라 지원

---

## 5. 단계별 마일스톤 및 현재 진행 현황
| 단계 | 내용 | 상태 |
| :--- | :--- | :--- |
| **M0. 설계 및 환경 구성** | 폴더 구조, JSON/좌표계 규약 문서화, D 드라이브 Python 3.11 환경 구축 | **완료** |
| **M1. Unity RoomMapper 구현** | Low Poly 프리팹 7종, `RoomGenerator`, `SceneJsonLoader`, 샘플 방 JSON 구축 | **코드 구현 완료** *(Unity 실행 확인 대기)* |
| **M2. Python AI 파이프라인 검증** | `YOLO11n-seg + Open3D` 구현 및 샘플 RGB+Depth 역투영 오차·E2E 테스트 통과 | **완료** |
| **M3. Android AR Scanner 준비** | `ARScannerController`, `ScanHttpUploader`, Wi-Fi FastAPI 서버, 자동 씬 빌더 구축 | **코드 준비 완료** *(Unity Android 모듈 설치 및 APK 빌드 대기)* |
| **M4. 실측 방 통합 시연** | `SM-S937N` 실측 방 스캔 → Wi-Fi 전송 → Unity Low Poly 방 생성 최종 데모 | **예정** |

---

## 6. 기대 효과 및 활용 방안
* 실제 방 사진 몇 장만으로 빠르게 가구 배치와 동선을 3D 가상 환경으로 옮길 수 있어 **인테리어 시뮬레이션, 실내 공간 프로토타이핑, VR/게임 레벨 자동 생성**의 기초 파이프라인으로 활용 가능
