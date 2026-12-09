# bench summary 20261209-00daad4

runs: 3; pass rate: 0.000; tokens: 706823; seconds: 2023.7
agent: deepseek-official/deepseek-flash (3)

audit: runs audited 3, defect candidates 1

| task | runs | pass | fail | partial | error | timeout | limit | calls | tokens | s |
|---|---|---|---|---|---|---|---|---|---|---|
| korpus-2d | 3 | 0 | 0 | 3 | 0 | 0 | 0 | 220 | 706823 | 2023.7 |

| task | repeat | verdict | calls | tokens | s | agent |
|---|---|---|---|---|---|---|
| korpus-2d | 1 | partial | 55 | 198822 | 601.8 | deepseek-official/deepseek-flash |
| korpus-2d | 2 | partial | 73 | 252319 | 686.3 | deepseek-official/deepseek-flash |
| korpus-2d | 3 | partial | 92 | 255682 | 735.6 | deepseek-official/deepseek-flash |
