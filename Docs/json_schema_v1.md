# Scene JSON Schema v1 (`scene.json`)

`AI_Pipeline`이 생성하고 `Unity_Project (02_RoomMapper)`가 로드하는 표준 공간 데이터 규격입니다.

## 1. 좌표계 및 단위 기준
* **단위:** 미터 (`m`)
* **좌표계:** **Unity World 좌표를 그대로 사용** (왼손 좌표계, `Y-up`, `+Z` 전방, `+X` 우측)
* **바닥 높이:** `room_bounds.floor_y` (ARCore 세션 원점 기준이라 0이 아닐 수 있음)
* **방향:** 벽이 X/Z축과 평행하도록 회전됨 (v1.1)

## 2. JSON 예시
```json
{
  "schema_version": "1.0",
  "scan_id": "sample_room_01",
  "room_bounds": {
    "width": 5.2,
    "height": 2.7,
    "depth": 4.4,
    "center_x": 0.0,
    "center_z": 2.2,
    "floor_y": 0.0
  },
  "objects": [
    {
      "id": "obj_001",
      "label": "bed",
      "confidence": 0.91,
      "position": [1.3, 0.0, 3.1],
      "yaw_deg": 180.0,
      "size": [1.5, 0.65, 2.05],
      "source_frames": 2
    }
  ]
}
```

## 3. 필드 명세
| 필드 | 타입 | 설명 |
| :--- | :--- | :--- |
| `room_bounds.width / height / depth` | float | 직사각형 방의 가로(X), 천장 높이(Y), 세로(Z) 크기 (m) |
| `room_bounds.center_x / center_z` | float | 방 중심의 X, Z 좌표 (m) |
| `room_bounds.floor_y` | float | 바닥 기준 Y 좌표 (기본 `0.0`) |
| `objects[].id` | string | 고유 ID (`obj_001`, ...) |
| `objects[].label` | string | `chair`, `desk`, `monitor`, `tv`(벽걸이), `laptop`, `dining table`, `bed`, `couch`, `potted plant` |
| `objects[].confidence` | float | YOLO 인식 신뢰도 (`0.0 ~ 1.0`) |
| `objects[].position` | float[3] | `[x, y, z]` — **물체 바닥 중심(Bottom-Center)** 기준 Unity 월드 좌표 |
| `objects[].yaw_deg` | float | Y축 회전각 (도 단위, `-180 ~ 180`) |
| `objects[].size` | float[3] | `[width(X), height(Y), depth(Z)]` 추정 바운딩 박스 크기 (m) |
| `objects[].source_frames` | int | 병합에 기여한 스냅샷 프레임 수 |
| `objects[].inferred` | bool (선택) | `true`면 직접 보이지 않고 모니터 위치로 추론한 책상 |
| `alignment_yaw_deg` | float (v1.1) | 벽을 X/Z축에 맞추려고 ARCore 좌표를 Y축으로 돌린 각도 |
