# bench summary 20261209-f45ed8d

runs: 2; pass rate: 0.000; tokens: 617884; seconds: 2385.8
agent: deepseek-official/deepseek-flash (2)

audit: runs audited 2, defect candidates 1

| task | runs | pass | fail | partial | error | timeout | limit | calls | tokens | s |
|---|---|---|---|---|---|---|---|---|---|---|
| korpus-3d | 2 | 0 | 1 | 0 | 1 | 0 | 0 | 125 | 617884 | 2385.8 |

| task | repeat | verdict | calls | tokens | s | agent |
|---|---|---|---|---|---|---|
| korpus-3d | 1 | fail | 81 | 424387 | 1666.3 | deepseek-official/deepseek-flash |
| korpus-3d | 2 | error | 44 | 193497 | 719.5 | deepseek-official/deepseek-flash |
