# bench summary 20261209-af04da2

runs: 4; pass rate: 0.000; tokens: 1409576; seconds: 5656.2
agent: deepseek-official/deepseek-flash (4)

audit: runs audited 4, defect candidates 1

| task | runs | pass | fail | partial | error | timeout | limit | calls | tokens | s | IoU mean (n) |
|---|---|---|---|---|---|---|---|---|---|---|---|
| korpus-3d | 3 | 0 | 3 | 0 | 0 | 0 | 0 | 227 | 1049308 | 4333.1 | 45.2913 (3) |

| task | runs | Оценка чертежа, среднее (n) | вердикты |
|---|---|---|---|
| korpus-2d | 1 | 90.90 (1) | partial |

| task | repeat | verdict | calls | tokens | s | agent | мера |
|---|---|---|---|---|---|---|---|
| korpus-2d | 1 | partial | 139 | 360268 | 1323.1 | deepseek-official/deepseek-flash | Оценка чертежа 90.90 (partial) |
| korpus-3d | 1 | fail | 81 | 336288 | 1468.9 | deepseek-official/deepseek-flash | 27.1848 |
| korpus-3d | 2 | fail | 64 | 368249 | 1527.3 | deepseek-official/deepseek-flash | 73.5469 |
| korpus-3d | 3 | fail | 82 | 344771 | 1336.9 | deepseek-official/deepseek-flash | 35.1422 |
