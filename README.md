# TFT-Data 데이터 명세

Tactical-Choice의 C++ 역직렬화와 런타임 ID 매핑을 위한 로컬 스냅샷 명세. 경로는 `TFT-Data/` 기준이다. JSON 18개를 임시 Python 스크립트로 재귀 순회해 키 존재 여부, 값 타입, 배열 크기, 중복, 참조 대상을 전수 확인했다. 루트와 컨테이너를 포함해 JSON 노드 136,443개를 검사했다. 디렉터리 트리에는 이미지 592개를 포함한 파일 610개를 모두 열거한다.

- **관측**은 현재 파일에서 확인한 사실이다. 범위, 개수, 정렬 및 고유성은 C# 직렬화 규칙으로 명시된 경우에만 다음 수집본에도 적용되는 규칙으로 취급할 수 있다.
- **코드**는 해당 JSON을 만드는 C# 코드에서 확인한 분기 또는 제약이다. **미확인**은 저장값과 C# 변환 코드로 결정할 수 없는 의미다.
- 키 계층에서 `[]`는 배열 원소, `{…}`는 동적 객체 키, `?`는 저장 시 생략 가능한 필드다. 표의 **항상**은 상위 객체가 존재할 때 현 스냅샷에 해당 키가 항상 있었다는 뜻이다. `integer`는 JSON에서 소수부 없는 정수 표기, `number`는 정수·소수 표기를 모두 받는 수치다. 배열 크기는 **현재 관측한 범위**다.
- 18개 파일에 중복 JSON 객체 키는 없었다. 배열에서 값이 완전히 같은 원소가 반복된 경로는 `Items/Combination/Combinations.json`의 `componentIds[]`와 `Roster/Champions/data.json`의 `recommendedBuilds[][]`였다. 속성이 다른 객체들은 완전 중복이 아니므로 챔피언 ID와 좌표 등 업무 키의 중복을 별도로 검증했다.
- 현 스냅샷에서 `null`은 `Roster/Champions/Position.json`의 통계 필드 두 개에서만 발견됐다. 빠진 키, 빈 배열, `null`, 숫자 0은 서로 다른 상태다. 객체 멤버의 저장 순서는 매핑의 기준이 되지 않는다.
- 예시는 실제 저장값을 발췌한 유효한 JSON이다. 데이터가 큰 예시는 필요한 레코드나 배열 원소만 남겼으며, 개수는 각 절의 전수 집계가 기준이다.

## 이미지 공통 필드

| 필드 | 타입·존재 | 의미 |
|---|---|---|
| `image` | 비어 있지 않은 string, 해당 파일에서 항상 | 그 JSON 파일의 상위 디렉터리 기준 이미지 경로. 모든 값은 `Images/`로 시작한다. |
| `hashes` | object, 해당 파일에서 항상 | 이미지 인식용 지각 해시 객체. |
| `hashes.dHash` | string, 항상 | DifferenceHash. 소문자 16진수 16자리. 선행 0 포함. |
| `hashes.pHash` | string, 항상 | PerceptualHash. 소문자 16진수 16자리. 선행 0 포함. |

**관측** — 실제 이미지 592개와 상세 레코드의 이미지 경로 592개가 일대일로 대응한다. 경로의 파일명에서 확장자를 뺀 값은 모두 해당 레코드의 `id`와 일치한다. `Items/index.json`의 해시는 상세 파일에서 복제한 값이라 이미지 경로와 별도로 검증했다.

**코드** — `Modules/ImageHash.cs`는 저장된 이미지로 각 해시를 계산하고 결과를 `x16` 형식으로 직렬화한다. 해시는 이미지 특징값이며 여러 ID에서 같을 수 있다.

## 루트

### `NextAction.json`

수집 코드의 Server Action 이름 → 식별자 설정. 루트 객체에 키 4개, 배열 0개.

```text
$
├── getTftCompAugmentTiersAction
├── getTftStatsCompsDataAction
├── getTftStatsPositionDataAction
└── getTftCompBuildUpAction
```

| 경로 | 타입·존재 | 의미 |
|---|---|---|
| `$.getTftCompAugmentTiersAction` | string, 항상 | `RecommendedAugments.json` 생성에 쓰는 증강체 등급 액션 ID. |
| `$.getTftStatsCompsDataAction` | string, 항상 | 덱 통계 이름의 액션 ID. 현재 C# 출력 코드에서 이 값을 읽는 곳은 확인되지 않았다. |
| `$.getTftStatsPositionDataAction` | string, 항상 | `Position.json` 생성에 쓰는 챔피언 배치 통계 액션 ID. |
| `$.getTftCompBuildUpAction` | string, 항상 | `BuildUp.json` 생성에 쓰는 레벨별 배치 조합 액션 ID. |

**관측** — 값 네 개 모두 소문자 16진수 40자리이며 서로 다르다. 도메인 레코드와 연결되는 외래 ID는 없다.

**코드** — `NextAction.cs`는 지정된 네 액션을 모두 찾아야 저장한다. 발견 순으로 이름을 등록하며 중복 이름의 후속 발견은 건너뛴다. 패턴은 대·소문자 16진수 및 40자리 이상을 허용한다.

```json
{
  "getTftCompAugmentTiersAction": "40139ffe40a444e9b910977334b8627acad8c03d69",
  "getTftStatsCompsDataAction": "605ece4a8ed1f090192087416dc45a50e9369b7cbc",
  "getTftStatsPositionDataAction": "408d73f333b66fd2d7e0071e8cbd20f1f245ef78db",
  "getTftCompBuildUpAction": "40b56378364aeb2a070e8743716c5ad2327a888663"
}
```

## `Augments/`

### `Augments/data.json`

전체 증강체의 이름, 목록 등급, 이미지 카탈로그. 루트 객체 배열에 310개, 내부 배열 0개.

```text
$[] → id, name, tier, image, hashes.{dHash,pHash}
```

| 경로 | 타입·존재 | 의미 |
|---|---|---|
| `$[].id` | string, 항상 | 증강체 식별자. `MetaDecks/RecommendedAugments.json`의 동적 키 대상. |
| `$[].name` | string, 항상 | 표시 이름. |
| `$[].tier` | string, 항상 | 전체 증강체 목록의 등급. 관측 분포는 `OP` 33, `S` 106, `A` 131, `B` 30, `C` 10. 점수 환산식은 미확인. |
| `$[].image`, `$[].hashes.{dHash,pHash}` | 이미지 공통 필드, 항상 | 증강체 이미지와 해시. JPG 183개, PNG 127개. |

**관측** — 등급별 연속 블록 순서는 `OP → S → A → B → C`. ID 310개는 고유하지만 해시의 고유값은 dHash 279개, pHash 279개, 두 값의 쌍 284개다.

**코드** — `Augments.cs`는 위 다섯 등급만 수집하고 페이지의 등급 및 항목 순서대로 저장한다. ID는 이미지 URL의 확장자 없는 파일명을 디코딩해 구하며 동일 ID는 처음 한 건을 유지한다. 덱별 추천 등급은 별도 값이다.

```json
[
  {
    "id": "portable-forge",
    "name": "휴대용 대장간",
    "tier": "OP",
    "image": "Images/portable-forge.jpg",
    "hashes": {
      "dHash": "0c1c1c78ecf87978",
      "pHash": "993e69e42e603e47"
    }
  }
]
```

## `GameRules/`

세 파일 모두 JSON 객체를 쓰며 배열은 없다. 숫자처럼 보이는 키도 JSON에서는 문자열이다. 비용 축 `"1"`~`"5"`는 `Roster/Champions/data.json`의 `cost`와 대응한다. 로스터의 7코스트 4개(`rakan`, `sona`, `baron-nashor`, `smeech`)는 풀 수량과 리롤 확률에 대응하는 키가 없다.

### `GameRules/ChampionPool.json`

코스트별 챔피언 풀 수량. 루트 객체에 매핑 5개.

```text
$.{"1","2","3","4","5"} → integer
```

| 경로 | 타입·존재 | 의미 |
|---|---|---|
| `$.{cost}` | integer, 현재 키 5개 모두 존재 | 해당 코스트에 표시된 풀 유닛 수량. 단위는 개. 목록의 서로 다른 챔피언 종수와 별개다. |

**관측** — 키는 1부터 5까지 오름차순으로 기록됐다. 수량은 30, 25, 18, 10, 9개다.

**코드** — `GameRules/ChampionPool.cs`는 비용 1~5를 한 번씩 순회하고 원본 표의 `유닛 수`에서 양의 정수를 읽는다. 개별 챔피언 ID와 예외별 수량은 저장하지 않는다.

```json
{
  "1": 30,
  "2": 25,
  "3": 18,
  "4": 10,
  "5": 9
}
```

### `GameRules/Damage.json`

유닛 수별 및 스테이지별 피해량 표. 루트 객체 1개, 하위 매핑 2개, 수치 17개.

```text
$
├── unitDamage.{"1","2","3","4","5","6","7","8","9","10"} → integer
└── stageDamage.{"1","2","3","4","5","6","7"} → integer
```

| 경로 | 타입·존재 | 의미 |
|---|---|---|
| `$.unitDamage` | object, 항상 | 유닛 수 기준 피해량 표. |
| `$.unitDamage.{unitCount}` | integer, 관측 키 1~10 | 유닛 수에 대응하는 피해량 점수. 현재 값은 키 숫자와 같다. |
| `$.stageDamage` | object, 항상 | 스테이지 기준 피해량 표. |
| `$.stageDamage.{stage}` | integer, 관측 키 1~7 | 스테이지에 대응하는 피해량 점수. 현재 0, 2, 6, 7, 10, 12, 17. |

**코드** — `GameRules/Damage.cs`는 표 두 개를 위 순서로 매핑하고 각 표에서 행 번호에 1을 더해 키를 만든다. 각 행에서 0 이상의 정수 피해량을 읽는다. 따라서 각 테이블에서 중복 키는 생성되지 않는다. 두 값을 합산하는 방식, 유닛 수 집계의 예외, 현재 범위 밖의 동작은 이 직렬화 코드와 파일에서 정의하지 않는다.

```json
{
  "unitDamage": {
    "1": 1,
    "2": 2,
    "3": 3,
    "4": 4,
    "5": 5,
    "6": 6,
    "7": 7,
    "8": 8,
    "9": 9,
    "10": 10
  },
  "stageDamage": {
    "1": 0,
    "2": 2,
    "3": 6,
    "4": 7,
    "5": 10,
    "6": 12,
    "7": 17
  }
}
```

### `GameRules/Reroll.json`

플레이어 레벨별 상점 챔피언 코스트 등장 확률. 루트 객체에 레벨 11개, 레벨별 매핑 5개, 수치 55개.

```text
$.{level "1"…"11"}.{cost "1"…"5"} → number
```

| 경로 | 타입·존재 | 의미 |
|---|---|---|
| `$.{level}` | object, 관측 키 1~11 | 플레이어 레벨의 코스트별 확률 표. |
| `$.{level}.{cost}` | number, 각 레벨에 키 1~5 항상 | 코스트가 등장할 확률. 단위는 %, 값 25는 25%. |

**관측** — 숫자 55개가 모두 정수 표기이며 0~100 범위, 레벨별 합은 모두 100이다. 레벨과 코스트는 수치 오름차순으로 저장됐다.

**코드** — `GameRules/Reroll.cs`는 표의 행 순서에 1을 더해 레벨을 정하고 코스트 1~5를 한 번씩 추가한다. 대시 표기를 0으로 바꾸고 나머지는 `%`를 제거한 뒤 0~100의 `decimal`로 검증한다. 행 합계 검사와 개별 챔피언 확률 계산은 정의돼 있지 않다.

```json
{
  "1": {
    "1": 100,
    "2": 0,
    "3": 0,
    "4": 0,
    "5": 0
  },
  "6": {
    "1": 30,
    "2": 40,
    "3": 25,
    "4": 5,
    "5": 0
  },
  "11": {
    "1": 1,
    "2": 2,
    "3": 12,
    "4": 50,
    "5": 35
  }
}
```

## `Items/`

아이템 상세의 ID 공간은 기본, 조합, 유물, 찬란, 시너지 아이템을 포함한다. `Items/index.json`으로 타입과 상세 파일을 찾는다. `combination`에는 일반 완성 아이템, 상징, 조합 정보 없이 추가된 아이템이 함께 있다.

### `Items/index.json`

이미지 해시와 상세 파일 위치를 담은 통합 아이템 인덱스. 루트 객체 배열 138개, 내부 배열 0개.

```text
$[] → id, type, dataPath, hashes.{dHash,pHash}
```

| 경로 | 타입·존재 | 의미 |
|---|---|---|
| `$[].id` | string, 항상 | 아이템 유일 키. `dataPath`에 있는 상세 레코드의 `id`와 일치. |
| `$[].type` | string, 항상 | 아래 다섯 상세 분류 중 하나. |
| `$[].dataPath` | string, 항상 | `Items/` 기준 상세 JSON 상대 경로. 선택한 상세 파일에서 같은 ID를 조회한다. |
| `$[].hashes.{dHash,pHash}` | 이미지 공통 필드, 항상 | 상세 레코드의 이미지 해시 복제본. |

| `type` | `dataPath` | 레코드 |
|---|---|---:|
| `component` | `Combination/Components.json` | 10 |
| `combination` | `Combination/Combinations.json` | 59 |
| `artifact` | `Artifact/data.json` | 32 |
| `radiant` | `Radiant/data.json` | 36 |
| `synergy` | `Synergy/data.json` | 1 |

**관측** — 138개 ID가 모두 고유하다. 인덱스와 상세 파일은 ID와 해시까지 전부 일치하며 상세 파일 내 레코드 순서도 각 분류 안에서 유지됐다. 전체 배열은 `component` 10 → `combination` 55 → `artifact` 32 → `radiant` 36 → `synergy` 1 → `combination` 4 순. dHash 고유값은 125개, pHash는 138개다.

**코드** — `Items.cs`는 위 표 순서로 상세 파일을 순회하며 대소문자를 구분하는 ID 중복을 오류로 처리한다. `Items/SynergyItems.cs`와 `MetaDecks/DeckList.cs`는 수집 과정에서 신규 레코드를 인덱스 끝에 추가할 수 있다.

```json
[
  {
    "id": "DA_Component_BFSword",
    "type": "component",
    "dataPath": "Combination/Components.json",
    "hashes": {
      "dHash": "80c0c0e0a09c1c1f",
      "pHash": "c1d033372c353b67"
    }
  },
  {
    "id": "DA_Deathblade",
    "type": "combination",
    "dataPath": "Combination/Combinations.json",
    "hashes": {
      "dHash": "4ca4d4d4d899e3e6",
      "pHash": "90f27c5a3f68380f"
    }
  },
  {
    "id": "DA_Artifact_GoldCollector",
    "type": "artifact",
    "dataPath": "Artifact/data.json",
    "hashes": {
      "dHash": "e4dc98c2cc5a76ee",
      "pHash": "c44c377336bc1a96"
    }
  },
  {
    "id": "DA_ThiefsGlovesRadiant",
    "type": "radiant",
    "dataPath": "Radiant/data.json",
    "hashes": {
      "dHash": "3959555b57164e1c",
      "pHash": "a74a91afd833e0d4"
    }
  },
  {
    "id": "DA_Heavenscale19_DangerousItem",
    "type": "synergy",
    "dataPath": "Synergy/data.json",
    "hashes": {
      "dHash": "fafa63b3999dc845",
      "pHash": "d4055b7e406f2fe0"
    }
  }
]
```

### `Items/Artifact/data.json`

유물 아이템과 아이템별 추천 챔피언. 루트 객체 배열 32개. 추천 배열이 있는 32개 레코드에서 총 2,906개 참조, 배열 길이 78~94.

```text
$[] → id, name, rank, image, hashes.{dHash,pHash}, recommendedChampionIds?[]
```

| 경로 | 타입·존재 | 의미 |
|---|---|---|
| `$[].id` | string, 항상 | 유물 아이템 ID. 인덱스 타입은 `artifact`. |
| `$[].name` | string, 항상 | 유물 표시 이름. |
| `$[].rank` | integer, 항상 | 유물 목록의 1부터 시작하는 순번. 현재 1~32. 순위 산식은 미확인. |
| `$[].image`, `$[].hashes.{dHash,pHash}` | 이미지 공통 필드, 항상 | 유물 이미지와 해시. |
| `$[].recommendedChampionIds[]` | string 배열, 관측 32/32, 코드상 생략 가능 | 해당 아이템에 추천되는 챔피언 ID. 대상은 `Roster/Champions/data.json`. 별도 추천 점수는 없다. |

**관측** — 루트는 `rank` 오름차순. 루트 ID, 추천 배열 내부 ID는 각각 고유하다. 추천 전체에서 로스터의 ID 94개가 모두 등장한다.

**코드** — `Items/Artifact.cs`는 성공적으로 추가한 순서대로 `rank`를 부여하며 같은 ID의 후속 항목을 건너뛴다. `Items/Compatibility.cs`가 이후 상세 추천 목록의 행 순서를 유지하면서 매핑된 챔피언 ID의 첫 출현만 추가한다. 초기 유물 레코드에는 이 배열이 없고, 매핑된 추천이 0개면 호환성 수집에서 해당 레코드를 갱신하지 않는다.

```json
[
  {
    "id": "DA_Artifact_GoldCollector",
    "name": "황금 징수의 총",
    "rank": 1,
    "image": "Images/DA_Artifact_GoldCollector.png",
    "hashes": {
      "dHash": "e4dc98c2cc5a76ee",
      "pHash": "c44c377336bc1a96"
    },
    "recommendedChampionIds": [
      "jhin",
      "qiyana",
      "jinx"
    ]
  }
]
```

### `Items/Combination/Components.json`

아이템 조합에 쓰이는 재료 카탈로그. 루트 객체 배열 10개, 내부 배열 0개.

```text
$[] → id, name, image, hashes.{dHash,pHash}
```

| 경로 | 타입·존재 | 의미 |
|---|---|---|
| `$[].id` | string, 항상 | 재료 아이템 ID. 인덱스 타입은 `component`. |
| `$[].name` | string, 항상 | 재료 표시 이름. |
| `$[].image`, `$[].hashes.{dHash,pHash}` | 이미지 공통 필드, 항상 | 재료 이미지와 해시. |

**관측** — ID 10개는 고유하며 현재 문자열 오름차순으로 배치됐다. 모두 조합 레시피에서 사용된다. 덱의 핵심 재료는 뒤집개와 프라이팬을 제외한 8개 ID를 참조한다.

**코드** — `Items/Combination.cs`는 조합표의 위쪽 헤더를 먼저 읽고 왼쪽 헤더를 읽는다. 같은 ID와 이름은 첫 등록을 유지하며, 같은 ID에 다른 이름이 붙으면 오류다.

```json
[
  {
    "id": "DA_Component_BFSword",
    "name": "B.F. 대검",
    "image": "Images/DA_Component_BFSword.png",
    "hashes": {
      "dHash": "80c0c0e0a09c1c1f",
      "pHash": "c1d033372c353b67"
    }
  }
]
```

### `Items/Combination/Combinations.json`

완성 아이템과 상징의 종류 및 조합 레시피. 루트 객체 배열 59개. `componentIds` 59개 중 길이 2가 55개, 길이 0이 4개다.

```text
$[] → id, name, image, hashes.{dHash,pHash}, componentIds[]
```

| 경로 | 타입·존재 | 의미 |
|---|---|---|
| `$[].id` | string, 항상 | 완성 아이템 또는 상징 ID. 인덱스 타입은 `combination`. |
| `$[].name` | string, 항상 | 표시 이름. |
| `$[].image`, `$[].hashes.{dHash,pHash}` | 이미지 공통 필드, 항상 | 아이템 이미지와 해시. |
| `$[].componentIds[]` | string 배열, 항상 | `Components.json` 재료 ID. 길이 2일 때 두 개의 재료 투입을 나타낸다. 길이 0이면 이 레코드에 레시피가 기록되지 않았다. |

**관측** — ID는 고유하다. 순서를 무시하고 개수를 보존한 재료 쌍 55개도 고유하다. 10개 레시피는 같은 재료 ID를 두 번 사용한다. 빈 레시피는 `juggernaut`, `choreographer`, `manager`, `true-damage`이며 배열의 마지막 네 항목이다. 모든 레시피 참조 110개가 해소됐지만 dHash 고유값은 46개다.

**코드** — `Items/Combination.cs`는 조합표를 행 우선으로 읽어 위쪽 헤더 ID를 첫 번째, 왼쪽 헤더 ID를 두 번째로 저장한다. 이미 나온 결과 ID는 이름과 두 재료의 정렬된 목록이 같으면 건너뛰며 불일치하면 오류다. 재료 두 개가 같은 경우도 두 원소를 저장한다. `MetaDecks/DeckList.cs`에서 미매핑 아이템을 조합 카탈로그에 등록할 때 빈 `componentIds`를 넣는다. 빈 배열로 해당 아이템의 실제 제작 가능 여부는 판정할 수 없다.

```json
[
  {
    "id": "DA_Deathblade",
    "name": "죽음의 검",
    "image": "Images/DA_Deathblade.png",
    "hashes": {
      "dHash": "4ca4d4d4d899e3e6",
      "pHash": "90f27c5a3f68380f"
    },
    "componentIds": [
      "DA_Component_BFSword",
      "DA_Component_BFSword"
    ]
  },
  {
    "id": "juggernaut",
    "name": "전쟁기계 상징",
    "image": "Images/juggernaut.png",
    "hashes": {
      "dHash": "0000000000000000",
      "pHash": "92c63e393dc77114"
    },
    "componentIds": []
  }
]
```

### `Items/Radiant/data.json`

찬란한 아이템과 아이템별 추천 챔피언. 루트 객체 배열 36개. 추천 배열 36개에 총 3,374개 참조, 배열 길이 92~94.

```text
$[] → id, name, rank, image, hashes.{dHash,pHash}, recommendedChampionIds?[]
```

| 경로 | 타입·존재 | 의미 |
|---|---|---|
| `$[].id` | string, 항상 | 찬란한 아이템 ID. 인덱스 타입은 `radiant`. |
| `$[].name` | string, 항상 | 찬란한 아이템 표시 이름. |
| `$[].rank` | integer, 항상 | 찬란한 아이템 목록의 1부터 시작하는 순번. 현재 1~36. 순위 산식은 미확인. |
| `$[].image`, `$[].hashes.{dHash,pHash}` | 이미지 공통 필드, 항상 | 찬란한 아이템 이미지와 해시. |
| `$[].recommendedChampionIds[]` | string 배열, 관측 36/36, 코드상 생략 가능 | 추천 챔피언 ID. 대상은 `Roster/Champions/data.json`. 별도 점수는 없다. |

**관측** — 루트는 `rank` 오름차순. 루트 ID와 추천 배열 내부 ID는 각각 고유하다. 추천 전체에서 로스터 ID 94개가 모두 등장한다. 일반 조합 아이템에 대한 기본형 ID 필드는 없으며, 찬란 아이템의 ID 접미사 형태도 일정하지 않다.

**코드** — `Items/Radiant.cs`는 저장에 성공한 항목의 순번을 부여하며 중복 ID는 첫 출현을 남긴다. `Items/Compatibility.cs`는 원본 추천 행 순서대로 챔피언 ID를 매핑하고 중복을 제거한다. 초기 레코드에는 추천 배열이 없고, 매핑된 추천이 0개면 해당 레코드를 갱신하지 않는다.

```json
[
  {
    "id": "DA_ThiefsGlovesRadiant",
    "name": "찬란한 도적의 장갑",
    "rank": 1,
    "image": "Images/DA_ThiefsGlovesRadiant.png",
    "hashes": {
      "dHash": "3959555b57164e1c",
      "pHash": "a74a91afd833e0d4"
    },
    "recommendedChampionIds": [
      "pyke",
      "locke",
      "smeech"
    ]
  }
]
```

### `Items/Synergy/data.json`

등록된 시너지 아이템 카탈로그. 루트 객체 배열 1개, 내부 배열 0개.

```text
$[] → id, name, image, hashes.{dHash,pHash}
```

| 경로 | 타입·존재 | 의미 |
|---|---|---|
| `$[].id` | string, 항상 | 시너지 아이템 ID. 인덱스 타입은 `synergy`. |
| `$[].name` | string, 항상 | 아이템 표시 이름. |
| `$[].image`, `$[].hashes.{dHash,pHash}` | 이미지 공통 필드, 항상 | 시너지 아이템 이미지와 해시. |

**관측** — 유일한 레코드는 `DA_Heavenscale19_DangerousItem`이고 `lee-sin`의 단품 추천과 추천 빌드에서 참조한다. 시너지 자체의 ID나 효과 또는 획득 조건을 저장하는 필드는 없다.

**코드** — `Items/SynergyItems.cs`는 초기값으로 `[]`를 저장하며 새 ID를 등록 순서대로 추가한다. 동일 ID의 상세와 인덱스가 이미 있으면 재사용하며, 인덱스의 분류가 다르거나 상세가 누락되면 오류로 처리한다.

```json
[
  {
    "id": "DA_Heavenscale19_DangerousItem",
    "name": "야수의 두루마리",
    "image": "Images/DA_Heavenscale19_DangerousItem.png",
    "hashes": {
      "dHash": "fafa63b3999dc845",
      "pHash": "d4055b7e406f2fe0"
    }
  }
]
```

## `MetaDecks/`

**관측** — 네 파일에 모두 42개 덱이 한 번씩 나온다. `deckId` 집합과 배열 순서가 네 파일에서 일치한다. 모든 덱 ID는 소문자 16진수 32자리 문자열이다.

**코드** — `MetaDecks/DeckList.cs`는 덱 카드 링크의 `deckId`를 디코딩해 쓰고 처음 만난 덱만 처리한 뒤 네 배열에 같은 순서로 추가한다. ID의 길이와 진법은 고정 검증하지 않는다. `MetaDecks/MetaDeckReferences.cs`는 스냅샷 카탈로그에서 매핑된 참조를 문자열로 저장한다. 매핑에 실패하면 `{"unmappedSourceId":"원본 ID"}` 객체를 만들 수 있다. 아이템 중 신규 등록에 성공한 원본 참조는 등록된 아이템 ID 문자열로 바뀔 수 있다. 아래 표에서 **ID 참조**라고 표시한 필드에 이러한 코드상 변형이 적용되며 파일별 예외를 따로 적었다. 현재 저장된 해당 필드는 모두 문자열이며 미매핑 마커는 0개다.

### `MetaDecks/DeckList.json`

덱 요약, 목표 유닛, 시너지, 유연 편성 후보, 핵심 재료, 운용 조건. 루트 객체 배열은 42개.

```text
$[]
├── deckId, tier
├── units[] → championId?, star?, role?, priority?, radiantIds?[]
├── synergies?[] → synergyId, count?
├── flexChampionIds?[]
├── coreComponents?[] → itemId, count
└── requirements → rerollType?, reroll, strategy, emblemId?
```

| 경로 | 타입·존재 | 의미 |
|---|---|---|
| `$[].deckId` | string, 항상 | 네 메타 덱 파일의 연결 키. |
| `$[].tier` | string, 항상 | 덱 등급. `S` 6, `A` 6, `B` 7, `C` 5, `D` 18. |
| `$[].units[]` | object 배열, 항상 | 목표 편성 유닛. 총 343개, 덱당 7~9개. |
| `$[].units[].championId` | ID 참조, 관측 343/343 | 로스터 챔피언 ID. 코드상 원본 참조가 없으면 생략 가능. |
| `$[].units[].star` | integer, 관측 343/343, 코드상 생략 가능 | 표시할 목표 별 수, 또는 원본에 있는 별 수. 관측 1~3성. |
| `$[].units[].role` | string, 관측 343/343, 코드상 생략 가능 | 원본 유닛 역할 라벨. `carry`, `tank`, `cap`, `other`. `cap`의 구체 정의는 미확인. |
| `$[].units[].priority` | integer, 선택 128/343 | 목표 유닛의 우선순위로 전달된 값. 관측 1~5. 정확한 산식과 동점의 의미는 미확인. |
| `$[].units[].radiantIds[]` | 코드상 ID 참조 배열, 관측 0/343 | 유닛의 원본 아이템 분류가 `radiant`인 항목. 비어 있지 않을 때 저장. |
| `$[].synergies[]` | object 배열, 관측 42/42, 코드상 생략 가능 | 편성의 시너지 및 집계 수. 총 276개, 덱당 2~11개. |
| `$[].synergies[].synergyId` | ID 참조, 관측 276/276 | `Roster/Synergy/data.json`의 ID. 원본 참조가 없으면 코드상 `null` 가능. |
| `$[].synergies[].count` | integer, 관측 276/276, 코드상 생략 가능 | 원본 덱에 표시된 시너지 집계 수. 값은 1~7 또는 15. |
| `$[].flexChampionIds[]` | ID 참조 배열, 선택 7/42 | 유연 편성 후보의 챔피언 ID. 총 10개, 배열당 1~4개. |
| `$[].coreComponents[]` | object 배열, 선택 41/42 | 핵심 재료와 필요 개수. 총 238개, 배열당 2~8개. |
| `$[].coreComponents[].itemId` | ID 참조, 항상 | 통합 아이템 ID. 현 스냅샷은 모두 `component`. |
| `$[].coreComponents[].count` | integer, 항상 | 재료 개수. 관측 1~4개. 코드에서 원본 `copies`가 없으면 1, 음수면 0. |
| `$[].requirements` | object, 항상 | 덱을 운용하는 조건과 전략 표시. |
| `$[].requirements.rerollType` | string, 관측 42/42, 코드상 생략 가능 | 원본 리롤 유형. `none`, `1-2코 리롤/7렙`, `1-2코 리롤/8렙`, `3코 리롤/7렙`, `3코 리롤/8렙`, `라인 리롤(코어 3성작)`. |
| `$[].requirements.reroll` | boolean, 항상 | 원본 `isReroll`이 `true`인지 여부. 관측 `true` 18, `false` 24. |
| `$[].requirements.strategy` | string, 항상 | 덱 카드의 전략 배지 문구. `리롤 5`, `리롤 6`, `리롤 7`, `빠른 레벨업 8`, `빠른 레벨업 9`. |
| `$[].requirements.emblemId` | 코드상 ID 참조, 관측 0/42 | 원본이 상징을 필수로 표시하고 해당 아이템 참조가 있을 때 저장되는 통합 아이템 ID. |

**관측** — 덱은 티어별로 완전히 정렬돼 있지 않다. 덱 `f188d3980e8d85e6295d2a02ddd524d3`에서 `malzahar`와 `amumu`가 각각 다른 `star`, `priority`로 두 번 나온다. 덱 내 `synergyId`, 후보 챔피언 ID, 핵심 재료 ID는 각 배열에서 고유하다. 시너지 집계 수 276개 중 51개는 같은 시너지의 `levels`에 없는 값이다. 예를 들어 `beach-pop`의 덱 집계에는 4 또는 6이 등장한다. `rerollType`과 `strategy`는 별도 항목이며 같은 `1-2코 리롤/8렙`에 `리롤 5`와 `리롤 6`이 모두 관측된다.

**코드** — 덱 티어는 통합 등급 우선, 일반 통계 등급이 대체값이다. 유닛은 목록 순서대로 쓰고 상세에서 동일 챔피언의 첫 항목으로 누락 필드를 보완한다. 상세의 명시적 목표 별 수는 기존 별 수를 덮어쓸 수 있다. 유닛, 시너지, 유연 후보, 핵심 재료에 별도의 출력 정렬이나 ID 기준 중복 제거는 없다. `synergies`, `flexChampionIds`, `coreComponents`는 정규화한 결과가 비면 생략한다. `star`, `role`, `priority`, 시너지 `count`, `rerollType`은 원본의 스칼라를 복사하며 C#이 해당 스칼라의 관측 타입과 범위를 고정하지 않는다.

```json
[
  {
    "deckId": "4852cfb894cbd33aa7a0de965c9e15fd",
    "tier": "S",
    "units": [
      {
        "championId": "qiyana",
        "star": 3,
        "role": "carry",
        "priority": 1
      },
      {
        "championId": "graves",
        "star": 2,
        "role": "other"
      }
    ],
    "synergies": [
      {
        "synergyId": "bodyguard",
        "count": 2
      },
      {
        "synergyId": "heartsteel",
        "count": 1
      }
    ],
    "flexChampionIds": [
      "aurora"
    ],
    "coreComponents": [
      {
        "itemId": "DA_Component_ChainVest",
        "count": 2
      },
      {
        "itemId": "DA_Component_GiantsBelt",
        "count": 2
      }
    ],
    "requirements": {
      "rerollType": "1-2코 리롤/7렙",
      "reroll": true,
      "strategy": "리롤 6"
    }
  }
]
```

### `MetaDecks/BuildUp.json`

레벨별 덱 빌드업 사례의 통계와 보드 좌표. 루트 객체 배열 42개, 레벨 294개, 조합 2,892개, 배치 원소 20,737개.

```text
$[]
├── deckId
└── levels[]
    ├── level
    └── compositions[]
        ├── play, winRate
        └── champions[]
            ├── 일반 유닛 → championId, x, y
            └── 특수 유닛 → unitId, unitType, x, y
```

| 경로 | 타입·존재 | 의미 |
|---|---|---|
| `$[].deckId` | string, 항상 | `DeckList.json`의 덱 ID. |
| `$[].levels[]` | object 배열, 항상 | 레벨별 그룹. 덱당 6~8개. |
| `$[].levels[].level` | integer, 항상 | 플레이어 레벨. 현재 4~11, 코드상 양의 정수. |
| `$[].levels[].compositions[]` | object 배열, 항상 | 해당 레벨의 관측 배치 조합. 그룹당 1~10개. |
| `$[].levels[].compositions[].play` | number, 항상 | 원본 조합 플레이 집계. 전부 정수 표기, 1~31,931회. 표본 집계 기간과 모집단은 미확인. |
| `$[].levels[].compositions[].winRate` | number, 항상 | 원본 조합 승률. 관측은 0~1 비율, 정수 표기 327개와 소수 표기 2,565개. 0.25는 25% 척도에 해당한다. |
| `$[].levels[].compositions[].champions[]` | object 배열, 항상 | 조합 내 배치 유닛. 일반과 특수 변형을 한 배열에 저장. 조합당 2~14개. |
| `…champions[].championId` | string, 일반 유닛 19,829개에서 항상 | `Roster/Champions/data.json`과 연결되는 일반 챔피언 ID. 특수 변형에는 없음. |
| `…champions[].unitId` | string, 특수 유닛 908개에서 항상 | 특수 유닛 식별자. 관측 고유값 10개 모두 별도 카탈로그 없음. 일반 변형에는 없음. |
| `…champions[].unitType` | string, 특수 유닛 908개에서 항상 | 특수 유닛 분류. 현 스냅샷에서는 모두 `special`. |
| `…champions[].x`, `…champions[].y` | integer, 두 변형에서 항상 | 보드 열·행 좌표. 관측 `x` 1~7, `y` 1~4. 화면의 앞·뒤 방향과 오프셋 규칙은 미확인. |

**관측** — 40개 덱은 레벨 4~10, 1개는 4~9, 1개는 4~11이다. 모든 레벨 그룹은 `play` 내림차순으로 나온다. 동일 조합 내 좌표 중복은 0개지만 103개 조합에는 같은 일반 `championId`가 여러 좌표에 배치된다. 전체 유닛 수가 레벨보다 큰 조합은 687개, 일반 유닛 수만으로도 레벨을 넘는 조합은 59개다. 레벨과 배열 길이로 배치 상한의 게임 규칙을 확정할 수 없다.

**코드** — `MetaDecks/BuildUp.cs`는 처음 출현한 레벨 순서로 그룹을 만들고 해당 레벨의 조합과 유닛을 원본 순서대로 저장한다. 플레이 수와 승률은 수치 원문을 복사하며 원본이 없거나 `null`이면 0으로 저장한다. 수치의 범위와 승률 환산은 검사하지 않는다. 따라서 이 파일의 0으로 실제 0과 수집 기본값을 구분할 수 없다. 좌표는 정수임을 검증하며, 범위·중복 제약이나 재정렬은 코드에 없다. 일반 유닛의 매핑에 실패하면 해당 유닛을 제외한다. 특수 분기로 분류되면 로스터와 대응 가능한 ID를 우선 쓰고 실패 시 원본 ID를 남긴다. 악기로 분류됐을 때 `unitType`은 `instrument`, 그 밖에는 원본 유형 또는 기본값 `special`이다. 코드상 입력 보드가 비거나 매핑으로 남는 유닛이 없다면 빈 배열이 가능하다.

| 미해소 특수 `unitId` | 출현 수 |
|---|---:|
| `DA_Demonvision19_InfernalIdol` | 277 |
| `DA_OceanSong19_Bongos` | 163 |
| `DA_OceanSong19_Rainstick` | 142 |
| `DA_OceanSong19_Maracas` | 138 |
| `DA_OceanSong19_Panflute` | 58 |
| `DA_OceanSong19_Steeldrum` | 47 |
| `DA_OceanSong19_Ukelele` | 39 |
| `DA_TrainingDummy` | 33 |
| `DA_VoidSpawn` | 6 |
| `DA_TheTower_TrainingDummy` | 5 |

```json
[
  {
    "deckId": "fadc3d3706da7a0582852e4cc069dcf4",
    "levels": [
      {
        "level": 4,
        "compositions": [
          {
            "play": 33,
            "winRate": 0.25,
            "champions": [
              {
                "championId": "taric",
                "x": 2,
                "y": 3
              },
              {
                "championId": "zoe",
                "x": 1,
                "y": 1
              },
              {
                "championId": "renekton",
                "x": 1,
                "y": 3
              },
              {
                "unitId": "DA_OceanSong19_Bongos",
                "unitType": "special",
                "x": 2,
                "y": 2
              }
            ]
          }
        ]
      }
    ]
  }
]
```

### `MetaDecks/ItemPriority.json`

덱별 챔피언 장비 추천과 상징·유물 착용 후보. 루트 객체 배열 42개.

```text
$[]
├── deckId
├── champions[]
│   ├── championId, priority?
│   └── core?[], important?[], optional?[], artifact?[], radiant?[]
├── emblems?[]
│   ├── 관측 착용 후보 객체 → itemId, championIds[]
│   └── 코드상 착용 후보 없는 항목 → item ID 참조
├── emblemIds?[] → 코드상 item ID string
└── artifactRecommendations?[]
    ├── 관측 착용 후보 객체 → artifactId, championId
    └── 코드상 착용 후보 없는 항목 → item ID 참조
```

| 경로 | 타입·존재 | 의미 |
|---|---|---|
| `$[].deckId` | string, 항상 | `DeckList.json`의 덱 ID. |
| `$[].champions[]` | object 배열, 항상 | 챔피언별 추천. 총 325개, 덱당 5~8개. |
| `$[].champions[].championId` | ID 참조, 항상 | 착용할 로스터 챔피언 ID. |
| `$[].champions[].priority` | number, 관측 325/325, 코드상 생략 가능 | 원본 장비 추천 우선순위. 관측 0.8~100, 정수 표기 71개, 소수 표기 254개. 점수 산식과 단위는 미확인. `DeckList.units[].priority`와 별개다. |
| `$[].champions[].core[]` | ID 참조 배열, 선택 214/325 | 핵심 아이템 ID. 배열 길이 1~2, 총 324개 참조. |
| `$[].champions[].important[]` | ID 참조 배열, 선택 318/325 | 중요 아이템 ID. 길이 1~5, 총 1,290개. |
| `$[].champions[].optional[]` | ID 참조 배열, 선택 183/325 | 선택 아이템 ID. 길이 1~5, 총 376개. |
| `$[].champions[].artifact[]` | ID 참조 배열, 선택 244/325 | 유물 아이템 ID. 길이 1~4, 총 627개. |
| `$[].champions[].radiant[]` | ID 참조 배열, 선택 205/325 | 찬란한 아이템 ID. 길이 1~3, 총 263개. |
| `$[].emblems[]` | 관측 object 배열, 선택 32/42 | 덱 차원의 상징 추천. 길이 1~3, 총 37개. 코드상 착용 후보 객체와 후보 없는 ID 참조가 혼합될 수 있음. |
| `$[].emblems[].itemId` | ID 참조, 관측 객체에서 항상 | 상징 아이템 ID. `Items/index.json`에서 `combination`으로 해소된다. |
| `$[].emblems[].championIds[]` | ID 참조 배열, 관측 객체에서 항상 | 상징 착용 후보 챔피언 ID. 길이 2~3, 총 109개. 코드상 빈 배열 가능. |
| `$[].emblemIds[]` | string 배열, 관측 0/42 | 상징 추천의 모든 항목이 착용 후보 없이 매핑된 단일 아이템 ID일 때 사용되는 별도 필드. |
| `$[].artifactRecommendations[]` | 관측 object 배열, 선택 37/42 | 덱 차원의 유물 추천. 길이 1~5, 총 63개. 코드상 착용 후보 유무에 따라 객체 또는 직접 ID 참조. |
| `$[].artifactRecommendations[].artifactId` | ID 참조, 관측 객체에서 항상 | 추천 유물의 통합 아이템 ID. |
| `$[].artifactRecommendations[].championId` | ID 참조, 관측 객체에서 항상 | 추천 유물 착용자 챔피언 ID. |

**관측** — 42개 덱 모두 `champions[]`가 `priority` 내림차순으로 저장됐다. 개별 목록 내부에 ID 중복이 없으며 같은 챔피언 행의 다섯 분류 간에도 교집합이 없다. 한 덱의 유물 추천에서 `DA_Artifact_Dawncore`에 착용자가 둘 있으므로 `artifactId`만으로 항목을 고유화할 수 없다. 23개 덱에서 챔피언별 장비 추천에, 17개 덱에서 상징 착용 후보에 해당 덱의 `DeckList.units`에 없는 로스터 챔피언이 있었다. 양쪽 파일에 `priority`가 제공된 동일 덱·챔피언 항목 125개에서 값이 일치한 건은 0개다.

**코드** — `MetaDecks/ItemPriority.cs`는 챔피언과 추천 항목을 원본 순서로 저장하며 정렬이나 중복 제거를 추가하지 않는다. 각 챔피언 입력에 다섯 분류 배열이 모두 필요하지만, 출력에서는 정규화 후 원소가 있는 분류만 쓴다. `priority`는 스칼라일 때 복사하며 숫자 타입이나 척도는 강제하지 않는다. 상징에 착용 후보 배열이 제공되면 `{itemId, championIds}`를 만들고 배열 없는 원소는 아이템 ID 참조를 그대로 쓴다. 상징 결과가 전부 문자열이면 `emblemIds`, 객체가 하나라도 있으면 `emblems`에 저장한다. 유물에 착용자가 있으면 `{artifactId, championId}`, 없으면 아이템 ID 참조만 저장한다. 아이템은 모두 동일한 통합 인덱스를 통해 해소하며 분류별 인덱스 타입을 코드에서 검증하지 않는다.

```json
[
  {
    "deckId": "4e5ae78810cc3e83e6158dea0b3fdf68",
    "champions": [
      {
        "championId": "mordekaiser",
        "priority": 63.6,
        "core": [
          "DA_EdgeOfNight"
        ],
        "important": [
          "slayer"
        ],
        "optional": [
          "DA_Bloodthirster"
        ],
        "artifact": [
          "DA_Artifact_WitsEnd"
        ],
        "radiant": [
          "DA_GuinsoosRagebladeRadiant"
        ]
      }
    ],
    "emblems": [
      {
        "itemId": "pentakill",
        "championIds": [
          "nidalee",
          "garen",
          "mel"
        ]
      }
    ],
    "artifactRecommendations": [
      {
        "artifactId": "DA_Artifact_BlightingJewel",
        "championId": "mel"
      }
    ]
  }
]
```

### `MetaDecks/RecommendedAugments.json`

덱별 추천 증강체와 추천 등급. 루트 객체 배열 42개. 덱당 추천 객체 멤버 8~30개, 총 멤버 1,084개, 고유 증강체 ID 173개. 내부 배열 0개.

```text
$[]
├── deckId
└── augments
    └── {augmentId} → tier
```

| 경로 | 타입·존재 | 의미 |
|---|---|---|
| `$[].deckId` | string, 항상 | `DeckList.json`의 덱 ID. |
| `$[].augments` | object, 항상 | 증강체 ID를 키로 쓰는 추천 매핑. |
| `$[].augments.{augmentId}` | object, ID별 조건부 | 해당 증강체의 추천 정보. 현 스냅샷의 모든 키가 `Augments/data.json`의 ID와 일치한다. |
| `$[].augments.{augmentId}.tier` | string, 항상 | 해당 덱 안에서의 증강체 추천 등급. `S` 220, `A` 560, `B` 304. |

**관측** — 덱별 객체에 `S → A → B` 블록 순서가 나타난다. 전체 증강체 등급과 덱별 등급의 문자열이 다른 항목은 930개다. 예를 들어 `portable-forge`의 전체 등급은 `OP`이고 덱 `4e5ae78810cc3e83e6158dea0b3fdf68`의 추천 등급은 `B`다.

**코드** — `MetaDecks/RecommendedAugments.cs`는 `S`, `A`, `B` 그룹을 그 순서로 읽고 동일 ID의 등급이 여러 개면 높은 등급 하나를 저장한다. 원본 그룹 배열이 모두 비면 빈 객체를 출력할 수 있다. 매핑 실패 시에도 원본 ID를 문자열 객체 키로 저장하므로 새 데이터에서는 카탈로그에 없는 키가 나올 수 있다.

```json
[
  {
    "deckId": "4e5ae78810cc3e83e6158dea0b3fdf68",
    "augments": {
      "DA_MadScience": {
        "tier": "S"
      },
      "max-build": {
        "tier": "A"
      },
      "portable-forge": {
        "tier": "B"
      }
    }
  }
]
```

## `Roster/`

### `Roster/Champions/data.json`

챔피언 기본 정보, 이미지, 해금 조건, 추천 아이템·빌드, 소속 시너지. 루트 객체 배열 94개. 이름, ID, 이미지 상대 경로는 각각 고유하다.

```text
$[]
├── id, name, cost, image, hashes.{dHash,pHash}
├── isUnlockable, unlockConditions[]
├── recommendedItemIds[]
├── recommendedBuilds[][]
└── synergyIds?[]
```

| 경로 | 타입·존재 | 의미 |
|---|---|---|
| `$[].id` | string, 항상 | 챔피언 식별자. 배치 통계, 덱 유닛, 유물·찬란 아이템 추천에서 사용하는 키. |
| `$[].name` | string, 항상 | 챔피언 표시 이름. |
| `$[].cost` | integer, 항상 | 챔피언 코스트. 단위는 골드. 현재 1코스트 15개, 2코스트 18개, 3코스트 16개, 4코스트 22개, 5코스트 19개, 7코스트 4개. |
| `$[].image`, `$[].hashes.{dHash,pHash}` | 이미지 공통 필드, 항상 | 챔피언 이미지와 해시. 관측 확장자는 WebP. |
| `$[].isUnlockable` | boolean, 코드상 항상 | 상세 페이지에 해금 조건 카드가 있는지 여부. 카드가 있으면 `true`, 없으면 `false`. |
| `$[].unlockConditions[]` | string 배열, 코드상 항상 | 해금 조건 카드의 목록 항목별 조건 문구. 일반 챔피언은 빈 배열이며, 여러 조건은 각각 별도 원소로 저장한다. |
| `$[].recommendedItemIds[]` | string 배열, 항상 | 단품 추천. 94개 배열이 모두 길이 5, 총 470개 참조. |
| `$[].recommendedBuilds[]` | 배열의 배열, 항상 | 묶음 추천. 챔피언당 5개 묶음, 총 470개. |
| `$[].recommendedBuilds[][]` | string, 각 묶음에서 항상 | 묶음에 드는 아이템 ID. 각 묶음은 정확히 3개 참조, 총 1,410개. |
| `$[].synergyIds[]` | string 배열, 관측 94/94, 초기 출력에는 없음 | 소속 시너지 ID. 길이 1~3, 총 192개 참조와 고유값 47개. |

**관측** — 단품 추천의 470개 참조는 `combination` 469개, `synergy` 1개다. 추천 빌드의 1,410개 참조는 `combination` 1,399개, `artifact` 5개, `synergy` 5개, `component` 1개다. `samira`의 빌드에 `DA_Component_BFSword`가 포함된다. 같은 아이템 슬롯이 반복된 묶음은 49개이며, 동일 챔피언의 5개 묶음 중 아이템 순서를 무시해도 같은 묶음은 없었다. 단품 추천과 시너지 배열은 각 배열에서 고유하다. 챔피언 배열은 코스트나 ID순으로 정렬돼 있지 않으며 시너지 배열은 시너지 카탈로그의 순서를 따른다.

**코드** — `Roster/Champions.cs`는 중복 제거한 상세 URL을 순회하며 루트 배열을 만들고 별도로 정렬하지 않는다. 챔피언 이미지의 파일명에서 ID를 만들며 대소문자 무시 비교에서 충돌하면 오류다. 해금 아이콘 또는 “해금 조건” 제목이 있는 카드의 목록 항목을 읽어 `unlockConditions`에 저장하고, 조건 카드가 있는지 `isUnlockable`로 기록한다. 해금 조건 카드에 목록 항목이 없으면 수집 오류로 처리한다. 추천 입력 영역 10개 중 앞 5개는 각각 아이템 3개, 뒤 5개는 각각 1개로 검증한다. 한 영역에서 필요한 수의 ID가 모두 매핑됐을 때만 저장하므로 출력의 바깥 배열 길이는 5보다 작아지거나 0이 될 수 있다. 추천 영역 순서와 영역 안의 순서를 보존하며 같은 아이템의 반복을 제거하지 않는다. 아이템 이미지에서 얻은 ID를 통합 인덱스와 상세 파일에서 찾으며, 인덱스에 없는 아이템은 시너지 아이템으로 등록을 시도한다. 이후 `Roster/Synergy.cs`가 `synergyIds`를 빈 배열로 초기화하고 매핑 결과를 기록한다.

```json
[
  {
    "id": "lee-sin",
    "name": "리 신",
    "cost": 5,
    "image": "Images/lee-sin.webp",
    "hashes": {
      "dHash": "fcf2f3fbdcd2e2e6",
      "pHash": "cc332b5bc62c5d83"
    },
    "recommendedItemIds": [
      "DA_Heavenscale19_DangerousItem",
      "DA_Bloodthirster"
    ],
    "recommendedBuilds": [
      [
        "DA_EdgeOfNight",
        "DA_Heavenscale19_DangerousItem",
        "DA_SteraksGage"
      ],
      [
        "DA_Bloodthirster",
        "DA_Heavenscale19_DangerousItem",
        "DA_SteraksGage"
      ]
    ],
    "synergyIds": [
      "gu-feng"
    ]
  }
]
```

### `Roster/Champions/Position.json`

챔피언별 7×4 보드 좌표에서 관측된 승률과 배치 빈도. 루트 객체 배열 94개, 챔피언당 좌표 28개 고정, 총 좌표 2,632개.

```text
$[]
├── championId
└── positions[] → x, y, winRate, frequency
```

| 경로 | 타입·존재 | 의미 |
|---|---|---|
| `$[].championId` | string, 항상 | `Roster/Champions/data.json`의 챔피언 ID. |
| `$[].positions[]` | object 배열, 항상 | 좌표별 통계 또는 결측 항목. |
| `$[].positions[].x` | integer, 항상 | 열 번호. 1~7. |
| `$[].positions[].y` | integer, 항상 | 행 번호. 1~4. |
| `$[].positions[].winRate` | number 또는 null, 키는 항상 | 해당 좌표에서의 승률. 단위는 %, 0~100. 소수 표기 2,606개, 정수 표기 21개, null 5개. |
| `$[].positions[].frequency` | number 또는 null, 키는 항상 | 해당 좌표에 배치된 빈도. 단위는 %. 소수 표기 2,627개와 null 5개. 숫자는 약 0.00024951~75.18836761%. |

**관측** — 94개 챔피언 ID와 순서가 로스터와 일치한다. 좌표는 모두 고유하며 `(1,1)`부터 `(7,4)`까지 행 우선(`y` 우선, 같은 행에서 `x` 증가)이다. 통계 두 값이 함께 null인 좌표는 `sona`의 `(2,3)`, `(3,3)`, `(7,3)`, `(1,4)`와 `teemo`의 `(7,4)`다. 챔피언마다 수치가 있는 좌표의 빈도 합은 수치 정밀도 범위에서 100%다. 위치 정보의 샘플 기간, 모집단, 화면 앞·뒤 방향은 미확인이다.

**코드** — `Roster/ChampionPosition.cs`는 원본의 0~1 비율을 검증하고 100을 곱해 저장한다. 원본 값의 부재·null·`$undefined`는 해당 지표의 null로 기록하며, 원본에 행 자체가 없는 좌표는 두 지표가 모두 null인 좌표를 채운다. 두 지표는 독립적으로 비어 있을 수 있다. 좌표의 범위를 강제하며 좌표가 중복되거나 두 통계 모두 유효한 값이 전혀 없으면 해당 챔피언을 제외한다. 루트에는 성공한 챔피언을 목록 순서로 저장하며 이미지 파일명 기반 ID의 대소문자 무시 중복도 수집 오류로 처리한다. 각 챔피언의 28칸은 `(y−1)×7+(x−1)` 순으로 기록한다. 이 파일의 승률은 `BuildUp.json`에 관측된 0~1 비율과 척도가 다르다.

```json
[
  {
    "championId": "sona",
    "positions": [
      {
        "x": 1,
        "y": 1,
        "winRate": 59.1058741985791,
        "frequency": 18.80294539293627
      },
      {
        "x": 2,
        "y": 3,
        "winRate": null,
        "frequency": null
      }
    ]
  }
]
```

### `Roster/Synergy/data.json`

시너지 식별자, 표시 이름, 발동 단계 기준, 이미지 카탈로그. 루트 객체 배열 50개. `levels` 배열 길이 0~7, 단계 값 총 89개.

```text
$[] → id, name, levels[], image, hashes.{dHash,pHash}
```

| 경로 | 타입·존재 | 의미 |
|---|---|---|
| `$[].id` | string, 항상 | 시너지 식별자. 챔피언 소속 및 덱 시너지의 대상. |
| `$[].name` | string, 항상 | 시너지 표시 이름. |
| `$[].levels[]` | integer 배열, 항상 | 원본에 표시된 시너지 발동 단계별 집계 수. 값은 1, 2, 3, 4, 5, 6, 7, 10, 13, 15, 21 중 하나. |
| `$[].image`, `$[].hashes.{dHash,pHash}` | 이미지 공통 필드, 항상 | 시너지 아이콘과 해시. |

**관측** — 각 시너지의 단계 수 분포는 0개 22건, 1개 1건, 2개 5건, 3개 13건, 4개 8건, 7개 1건이다. 값이 있는 배열은 모두 오름차순이고 중복이 없다. 시너지 ID 50개는 고유하지만 dHash 고유값은 13개다. `rising-star`, `superstar`, `titan`은 어떤 로스터 챔피언의 `synergyIds`에도 없었다.

**코드** — `Roster/Synergy.cs`는 원본 카드 순서로 시너지를 저장하고 단계 노드가 있으면 순서대로 양의 정수를 읽어 첫 출현만 유지한다. 단계 노드가 없으면 빈 배열을 저장한다. 빈 배열로 발동 단계의 실제 유무나 특수 시너지의 발동 규칙을 결정할 수 없다. 시너지 ID는 대소문자 무시 비교에서 유일해야 하며 매핑된 챔피언의 `synergyIds`에 시너지 ID를 한 번 추가한다.

```json
[
  {
    "id": "freestyle",
    "name": "프리스타일",
    "levels": [],
    "image": "Images/freestyle.png",
    "hashes": {
      "dHash": "0000000000000000",
      "pHash": "c46669131b9db3cc"
    }
  },
  {
    "id": "beach-pop",
    "name": "비치 팝",
    "levels": [
      3,
      5,
      7
    ],
    "image": "Images/beach-pop.png",
    "hashes": {
      "dHash": "0000000000000000",
      "pHash": "95a93ea96f526852"
    }
  }
]
```

## 파일 간 ID 참조 통합표

경로는 모두 `TFT-Data/` 기준이다. 수는 참조 **출현 수**로 같은 ID의 반복도 포함한다. 관측 카탈로그 참조는 대소문자를 바꾸지 않은 문자열 비교로 검증했다.

| 출발 파일과 필드 | 대상 키 | 관측 결과 |
|---|---|---|
| `Items/index.json`의 `[].id` + `[].dataPath` | `Items/{dataPath}`의 `[].id` | 138/138. `type`과 해시 복제본도 해당 상세와 일치. |
| `Items/Combination/Combinations.json`의 `[].componentIds[]` | `Items/Combination/Components.json`의 `[].id` | 110/110. 동일 레시피 내 재료 반복 가능. |
| `Items/Artifact/data.json`의 `[].recommendedChampionIds[]` | `Roster/Champions/data.json`의 `[].id` | 2,906/2,906. |
| `Items/Radiant/data.json`의 `[].recommendedChampionIds[]` | `Roster/Champions/data.json`의 `[].id` | 3,374/3,374. |
| `Roster/Champions/data.json`의 `[].recommendedItemIds[]`, `[].recommendedBuilds[][]` | `Items/index.json`의 `[].id` | 470/470, 1,410/1,410. 추천 묶음은 여러 아이템 분류가 섞일 수 있음. |
| `Roster/Champions/data.json`의 `[].synergyIds[]` | `Roster/Synergy/data.json`의 `[].id` | 192/192. |
| `Roster/Champions/Position.json`의 `[].championId` | `Roster/Champions/data.json`의 `[].id` | 94/94. 이번 스냅샷은 일대일로 대응. |
| `MetaDecks/{BuildUp,ItemPriority,RecommendedAugments}.json`의 `[].deckId` | `MetaDecks/DeckList.json`의 `[].deckId` | 파일별 42/42. |
| `MetaDecks/DeckList.json`의 `[].units[].championId`, `[].flexChampionIds[]` | `Roster/Champions/data.json`의 `[].id` | 343/343, 10/10. |
| `MetaDecks/DeckList.json`의 `[].synergies[].synergyId` | `Roster/Synergy/data.json`의 `[].id` | 276/276. 집계 수가 시너지 발동 단계와 같아야 한다는 제약은 없음. |
| `MetaDecks/DeckList.json`의 `[].coreComponents[].itemId` | `Items/index.json`의 `[].id` → `Combination/Components.json` | 238/238. 관측 타입은 전부 `component`. |
| `MetaDecks/DeckList.json`의 `[].requirements.emblemId`, `[].units[].radiantIds[]` | `Items/index.json`의 `[].id` | 두 경로 모두 현 스냅샷에 없음. C# 조건부 출력. |
| `MetaDecks/BuildUp.json`의 `[].levels[].compositions[].champions[].championId` | `Roster/Champions/data.json`의 `[].id` | 19,829/19,829. |
| `MetaDecks/BuildUp.json`의 `[].levels[].compositions[].champions[].unitId` | 특수 유닛 카탈로그 없음 | 0/908, 고유 ID 10종. 챔피언·아이템·시너지·증강체 카탈로그와도 일치 없음. |
| `MetaDecks/ItemPriority.json`의 `[].champions[].championId`, `[].emblems[].championIds[]`, `[].artifactRecommendations[].championId` | `Roster/Champions/data.json`의 `[].id` | 325/325, 109/109, 63/63. |
| `MetaDecks/ItemPriority.json`의 `[].champions[].core[]`, `important[]`, `optional[]` | `Items/index.json`의 `[].id` | 각각 324/324, 1,290/1,290, 376/376. 관측 타입은 전부 `combination`. |
| `MetaDecks/ItemPriority.json`의 `[].champions[].artifact[]`, `[].artifactRecommendations[].artifactId` | `Items/index.json`의 `[].id` → `Artifact/data.json` | 627/627, 63/63. 관측 타입은 전부 `artifact`. |
| `MetaDecks/ItemPriority.json`의 `[].champions[].radiant[]` | `Items/index.json`의 `[].id` → `Radiant/data.json` | 263/263. 관측 타입은 전부 `radiant`. |
| `MetaDecks/ItemPriority.json`의 `[].emblems[].itemId` | `Items/index.json`의 `[].id` → `Combination/Combinations.json` | 37/37. 후보 없는 직접 ID 및 `emblemIds[]`는 코드상 변형이며 관측 0개. |
| `MetaDecks/RecommendedAugments.json`의 `[].augments` 객체 키 | `Augments/data.json`의 `[].id` | 1,084/1,084. 고유 ID 173개. |
| `Roster/Champions/data.json`의 `[].cost` | `GameRules/ChampionPool.json`의 코스트 키 및 `GameRules/Reroll.json`의 하위 코스트 키 | 비용 축 매핑. 90/94, 7코스트 4개 미해소. |
| `MetaDecks/BuildUp.json`의 `[].levels[].level` | `GameRules/Reroll.json`의 레벨 키 | 레벨 축 매핑. 294/294. |

**ID 공간 충돌** — `Roster/Synergy/data.json`의 시너지와 `Items/index.json`의 상징 아이템에서 20개 ID 문자열이 같고 두 이미지 해시도 각각 같다. 예를 들어 `arcanist`는 시너지와 그 상징 아이템에서 모두 나온다. 어떤 테이블을 조회할지는 출발 필드로 결정한다. 이름·아이콘 일치로 아이템과 시너지 간 명시적 관계가 추가되지는 않는다. `NextAction.json`의 액션 ID는 수집 설정에서만 사용하며, `Damage.json`의 숫자 키 역시 엔터티 ID와 연결되지 않는다.
