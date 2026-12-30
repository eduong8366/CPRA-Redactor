# Evaluation: rules-llm-test

Written by `tools/Redactor.Eval`. The documents and labels are synthetic ([labeling guide](../labeling-guide.md)); the labels follow a dataset convention, not a legal ruling. The results are for the local open model named below, not for a hosted one.

| Run | |
|---|---|
| Mode | rules+llm, rule set `rules-1`, prompt `llm-4`, 3 runs |
| Model | `qwen3:8b` (8.2B, Q4_K_M), digest `500a1f067a9f782620b40bee6f7b0c89e17ae61f686b92c24933e4ca4b2b8b41` |
| Server | Ollama 0.40.26, temperature 0, context 8192 tokens, reply limit 4000 tokens, chunks of 2000 tokens with 200 of overlap |
| Split | `test`: 30 documents, 39 pages, 293 sensitive and 169 released labels |
| Dataset SHA-256 | `8b367fe87cc02bfdad34b1b741fd5f4705bff4b68b0ab82fd2af50143a316432` |
| Commit | `f37a0570e502a3517ed055330cfb560e77861490` |
| Extractor | PdfPig 0.1.16: nearest-neighbour words, Docstrum blocks, unsupervised reading order |
| Date | 2026-12-30 05:26 UTC |

This split was held out: neither the rules nor the prompt was changed after looking at it. It comes from the same templates as `dev`, with other values, so it says little about new kinds of document.

Cells with a range show the mean over the runs, then the lowest and highest run in parentheses. A single value means every run gave the same result.

## Summary

| Measure (all categories) | Rules only | Rules plus AI |
|---|---:|---:|
| Recall | 41.3% | 97.6% |
| Precision | 67.2% | 76.1% (75.9% to 76.3%) |
| F2 | 0.448 | 0.924 (0.923 to 0.924) |
| Character leak rate | 60.1% | 2.6% |
| Released values flagged | 34.9% | 48.5% (47.9% to 49.1%) |

![Bar chart of recall by category, rules only and rules plus AI. The table below has the same numbers.](rules-llm-test.svg)

## By category

| Category | Sensitive | Recall, rules only | Recall, rules plus AI | Precision, rules only | Precision, rules plus AI | F2, rules plus AI | Leak rate, rules plus AI | Released flagged, rules plus AI |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| `SSN` Social Security number | 6 | 100.0% | 100.0% | 100.0% | 100.0% | 1.000 | 0.0% | 0.0% |
| `PHONE` Personal phone number | 49 | 100.0% | 100.0% | 59.8% | 59.8% | 0.881 | 0.0% | 100.0% |
| `EMAIL` Personal email address | 32 | 100.0% | 100.0% | 55.2% | 55.2% | 0.860 | 0.0% | 100.0% |
| `PERSON_NAME` Name of a private person | 129 | 0.0% | 96.9% | – | 86.2% | 0.946 | 2.5% | 25.0% |
| `HOME_ADDRESS` Home or mailing address | 31 | 0.0% | 100.0% | – | 85.4% (83.8% to 88.6%) | 0.967 (0.963 to 0.975) | 3.0% | 14.3% (9.5% to 19.1%) |
| `DOB` Date of birth | 16 | 100.0% | 100.0% | 100.0% | 100.0% | 1.000 | 0.0% | – |
| `DL_NUMBER` Driver's license number | 9 | 100.0% | 100.0% | 100.0% | 100.0% | 1.000 | 0.0% | – |
| `FINANCIAL_ACCT` Bank, routing or card number | 9 | 100.0% | 100.0% | 100.0% | 61.4% (60.0% to 64.3%) | 0.888 (0.882 to 0.900) | 0.0% | – |
| `MEDICAL` Medical information | 12 | 0.0% | 75.0% | – | 100.0% | 0.790 | 22.3% | – |

## Hard cases by tag

| Tag | Sensitive | Recall, rules only | Recall, rules plus AI | Released | Released flagged, rules only | Released flagged, rules plus AI |
|---|---:|---:|---:|---:|---:|---:|
| `common-word-name` | 21 | 0.0% | 100.0% | – | – | – |
| `form-field` | 39 | 46.2% | 100.0% | 3 | 0.0% | 0.0% |
| `hyphenated-name` | 19 | 0.0% | 100.0% | – | – | – |
| `line-wrapped` | 28 | 25.0% | 100.0% | 3 | 100.0% | 100.0% |
| `look-alike` | – | – | – | 9 | 0.0% | 0.0% |
| `official-capacity` | – | – | – | 91 | 18.7% | 37.4% |
| `page-spanning` | 3 | 0.0% | 100.0% | – | – | – |
| `public-info` | – | – | – | 69 | 60.9% | 69.6% (68.1% to 71.0%) |
| `surname-only` | 41 | 0.0% | 95.1% | – | – | – |
| `table` | 64 | 59.4% | 100.0% | 24 | 25.0% | 58.3% |
| `word-break` | 4 | 100.0% | 100.0% | 3 | 100.0% | 100.0% |

## Runs

| Run | Recall | Precision | F2 | Leak rate | Chunks | Failed | Repaired | Unlocatable values | Invalid values | Tokens in | Tokens out | Seconds |
|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| 1 | 97.6% | 76.1% | 0.924 | 2.6% | 30 | 0 | 0 | 0 | 0 | 38708 | 19025 | 134.8 |
| 2 | 97.6% | 76.3% | 0.924 | 2.6% | 30 | 0 | 0 | 0 | 0 | 38708 | 18918 | 133 |
| 3 | 97.6% | 75.9% | 0.923 | 2.6% | 30 | 0 | 0 | 0 | 0 | 38708 | 18934 | 133 |

The model runs locally, so the cost is $0. A failed chunk's values count as missed; in the application its pages are flagged for manual reading.

## Missed items

Sensitive labels that no suggestion of their category overlaps, or that are only partly covered, in at least one run.

| Label | Category | Text | Tags | Covered characters (worst run) | Runs |
|---|---|---|---|---:|---:|
| test-004-05 | `MEDICAL` | migraine with aura |  | 0 of 16 | 3 of 3 |
| test-014-05 | `MEDICAL` | rheumatoid arthritis |  | 0 of 19 | 3 of 3 |
| test-020-26 | `HOME_ADDRESS` | 1651 Quail Run Court Cedar Grove, CA 95896 | page-spanning | 17 of 35 | 3 of 3 |
| test-024-05 | `MEDICAL` | asthma |  | 0 of 6 | 3 of 3 |
| test-028-04 | `PERSON_NAME` | Vivian Hickle |  | 0 of 12 | 3 of 3 |
| test-028-07 | `PERSON_NAME` | Vivian Hickle |  | 0 of 12 | 3 of 3 |
| test-028-08 | `PERSON_NAME` | Hickle | surname-only | 0 of 6 | 3 of 3 |
| test-028-10 | `MEDICAL` | a CPAP device at night |  | 10 of 18 | 3 of 3 |
| test-028-11 | `PERSON_NAME` | Hickle | surname-only | 0 of 6 | 3 of 3 |
| test-030-26 | `HOME_ADDRESS` | 8021 Willowbrook Drive, Apt 3 Riverbend, CA 95899 | page-spanning | 25 of 42 | 3 of 3 |

## False positives

Suggestions that do not overlap a sensitive label of their category, in at least one run. *HardNegative*: a labeled value that is released under the guide. *Unlabeled*: text with no label. *WrongCategory*: a sensitive value, named as another category. The rules' own false positives are counted here and listed in the rules-only report.

| Kind | Category | Found by rules | Added by AI |
|---|---|---:|---:|
| HardNegative | `EMAIL` | 26 | 0 |
| HardNegative | `HOME_ADDRESS` | 0 | 5 |
| HardNegative | `PERSON_NAME` | 0 | 20 |
| HardNegative | `PHONE` | 33 | 0 |
| Unlabeled | `FINANCIAL_ACCT` | 0 | 6 |
| Unlabeled | `HOME_ADDRESS` | 0 | 3 |

Added by the AI:

| Document | Kind | Category | Text | Labels | Runs |
|---|---|---|---|---|---:|
| test-007 | HardNegative | `PERSON_NAME` | Casandra Jast | test-007-08 | 3 of 3 |
| test-007 | HardNegative | `PERSON_NAME` | Christopher Steuber | test-007-05 | 3 of 3 |
| test-007 | HardNegative | `PERSON_NAME` | Francesco Hoeger | test-007-03 | 3 of 3 |
| test-007 | HardNegative | `PERSON_NAME` | Heather Herzog | test-007-02 | 3 of 3 |
| test-007 | HardNegative | `PERSON_NAME` | Heather Herzog | test-007-13 | 3 of 3 |
| test-007 | HardNegative | `PERSON_NAME` | Keshawn Bode | test-007-04 | 3 of 3 |
| test-007 | HardNegative | `PERSON_NAME` | Leif Zboncak | test-007-06 | 3 of 3 |
| test-007 | HardNegative | `PERSON_NAME` | Leif Zboncak | test-007-12 | 3 of 3 |
| test-007 | HardNegative | `PERSON_NAME` | Libbie Stehr | test-007-07 | 3 of 3 |
| test-008 | Unlabeled | `HOME_ADDRESS` | Riverside Internal Medicine |  | 3 of 3 |
| test-009 | Unlabeled | `FINANCIAL_ACCT` | AR-815445 |  | 3 of 3 |
| test-009 | Unlabeled | `FINANCIAL_ACCT` | INV-2026-2399 |  | 3 of 3 |
| test-010 | HardNegative | `HOME_ADDRESS` | 7501 Quail Run Court, Riverbend, CA 95898 | test-010-02 | 1 of 3 |
| test-010 | HardNegative | `PERSON_NAME` | Minerva O'Hara | test-010-15 | 3 of 3 |
| test-010 | HardNegative | `PERSON_NAME` | Minerva O'Hara | test-010-25 | 3 of 3 |
| test-012 | HardNegative | `HOME_ADDRESS` | 912 Mission Avenue, Oak Valley, CA 95895 | test-012-02 | 1 of 3 |
| test-017 | HardNegative | `PERSON_NAME` | Bao Collins | test-017-09 | 3 of 3 |
| test-017 | HardNegative | `PERSON_NAME` | Muhammad Kautzer | test-017-07 | 3 of 3 |
| test-017 | HardNegative | `PERSON_NAME` | Willie Hernandez | test-017-08 | 3 of 3 |
| test-018 | Unlabeled | `HOME_ADDRESS` | Valley Family Medicine |  | 1 of 3 |
| test-019 | Unlabeled | `FINANCIAL_ACCT` | AR-746453 |  | 3 of 3 |
| test-019 | Unlabeled | `FINANCIAL_ACCT` | INV-2026-6732 |  | 2 of 3 |
| test-020 | HardNegative | `HOME_ADDRESS` | 9805 Valley Oak Drive, Unit C, Oak Valley, CA 95895 | test-020-02 | 3 of 3 |
| test-020 | HardNegative | `PERSON_NAME` | Jonatan Rowe | test-020-15 | 3 of 3 |
| test-020 | HardNegative | `PERSON_NAME` | Jonatan Rowe | test-020-25 | 3 of 3 |
| test-022 | HardNegative | `HOME_ADDRESS` | 7111 Juniper Way, Riverbend, CA 95899 | test-022-02 | 1 of 3 |
| test-028 | Unlabeled | `HOME_ADDRESS` | Oak Valley Health Clinic |  | 3 of 3 |
| test-028 | HardNegative | `PERSON_NAME` | Manuela Roob | test-028-03 | 3 of 3 |
| test-028 | HardNegative | `PERSON_NAME` | Manuela Roob | test-028-06 | 3 of 3 |
| test-029 | Unlabeled | `FINANCIAL_ACCT` | AR-331427 |  | 3 of 3 |
| test-029 | Unlabeled | `FINANCIAL_ACCT` | INV-2026-9872 |  | 3 of 3 |
| test-030 | HardNegative | `HOME_ADDRESS` | 5416 Willowbrook Drive, Unit 12, Willow Creek, CA 95894 | test-030-02 | 3 of 3 |
| test-030 | HardNegative | `PERSON_NAME` | Kyle Johnson | test-030-15 | 3 of 3 |
| test-030 | HardNegative | `PERSON_NAME` | Kyle Johnson | test-030-25 | 3 of 3 |

The measures are defined in [the rules-only report](rules-only-dev.md#definitions). Reproduce with:

```
ollama pull qwen3:8b
dotnet run --project tools/Redactor.Eval -- --mode rules+llm --provider ollama --model qwen3:8b --runs 3 --split test --allow-test
```
