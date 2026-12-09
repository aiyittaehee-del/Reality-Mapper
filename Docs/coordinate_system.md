# 좌표계 변환 규약 (Unity ↔ OpenCV / Open3D)

## 1. 각 시스템 좌표축 정의
* **Unity World (왼손 좌표계):** `+X` 오른쪽, `+Y` 위, `+Z` 앞
* **Unity Camera (ARCore):** `+X` 오른쪽, `+Y` 위, `+Z` 카메라가 바라보는 앞
* **OpenCV / Open3D Camera (오른손 좌표계):** `+X` 오른쪽, `+Y` 아래, `+Z` 카메라가 바라보는 앞

## 2. 역투영(Back-Projection) 변환 공식
RGB/Depth 이미지 픽셀 `(u, v)`와 깊이 `d` (단위: m, 16-bit PNG 값 `raw_mm / 1000.0`)가 주어졌을 때:

1. **카메라 로컬 좌표 (OpenCV 기준):**
   $$X_{cv} = \frac{(u - c_x) \cdot d}{f_x}, \quad Y_{cv} = \frac{(v - c_y) \cdot d}{f_y}, \quad Z_{cv} = d$$

2. **Unity 카메라 로컬 좌표로 변환 (`Y`축 부호 반전):**
   $$X_{cam} = X_{cv}, \quad Y_{cam} = -Y_{cv}, \quad Z_{cam} = Z_{cv}$$

3. **Unity 월드 좌표로 변환:**
   `frames_meta.json`에 저장된 카메라 월드 위치 `T`와 회전 쿼터니언 `Q`를 적용합니다.
   $$P_{world} = R(Q) \cdot P_{cam} + T$$

> 이 변환을 거치면 AI 파이프라인 결과 좌표가 **처음부터 Unity 월드 좌표계**가 되므로, `UnityMapper`에서 별도 축 뒤집기 없이 `transform.position`에 그대로 배치할 수 있습니다.
