# bench summary 20261208-70238e9

runs: 12; pass rate: 0.750; tokens: 1681318; seconds: 4822.8
agent: deepseek-official/deepseek-flash (12)

audit: runs audited 12, defect candidates 7

| task | runs | pass | fail | partial | error | timeout | limit | calls | tokens | s | IoU mean (n) |
|---|---|---|---|---|---|---|---|---|---|---|---|
| korpus-3d | 3 | 0 | 3 | 0 | 0 | 0 | 0 | 183 | 1057369 | 3197.4 | 37.8817 (3) |
| loop-holes-diagonal | 3 | 3 | 0 | 0 | 0 | 0 | 0 | 98 | 215083 | 575.7 | 100.0000 (3) |
| loop-holes-swapped | 3 | 3 | 0 | 0 | 0 | 0 | 0 | 95 | 214414 | 533.6 | 100.0000 (3) |
| loop-pocket | 3 | 3 | 0 | 0 | 0 | 0 | 0 | 90 | 194452 | 516.1 | 100.0000 (3) |

| task | repeat | verdict | calls | tokens | s | agent | мера |
|---|---|---|---|---|---|---|---|
| korpus-3d | 1 | fail | 62 | 310264 | 868.6 | deepseek-official/deepseek-flash | 41.0592 |
| korpus-3d | 2 | fail | 70 | 402490 | 1222.1 | deepseek-official/deepseek-flash | 50.4667 |
| korpus-3d | 3 | fail | 51 | 344615 | 1106.7 | deepseek-official/deepseek-flash | 22.1193 |
| loop-holes-diagonal | 1 | pass | 30 | 69345 | 219.4 | deepseek-official/deepseek-flash | 100.0000 |
| loop-holes-diagonal | 2 | pass | 36 | 69068 | 173.1 | deepseek-official/deepseek-flash | 100.0000 |
| loop-holes-diagonal | 3 | pass | 32 | 76670 | 183.1 | deepseek-official/deepseek-flash | 100.0000 |
| loop-holes-swapped | 1 | pass | 23 | 59278 | 155.0 | deepseek-official/deepseek-flash | 100.0000 |
| loop-holes-swapped | 2 | pass | 35 | 79798 | 203.0 | deepseek-official/deepseek-flash | 100.0000 |
| loop-holes-swapped | 3 | pass | 37 | 75338 | 175.6 | deepseek-official/deepseek-flash | 100.0000 |
| loop-pocket | 1 | pass | 32 | 83964 | 264.8 | deepseek-official/deepseek-flash | 100.0000 |
| loop-pocket | 2 | pass | 26 | 54962 | 126.5 | deepseek-official/deepseek-flash | 100.0000 |
| loop-pocket | 3 | pass | 32 | 55526 | 124.8 | deepseek-official/deepseek-flash | 100.0000 |
