# Evaluation: rules-llm-dev

Written by `tools/Redactor.Eval`. The documents and labels are synthetic ([labeling guide](../labeling-guide.md)); the labels follow a dataset convention, not a legal ruling. The results are for the local open model named below, not for a hosted one.

| Run | |
|---|---|
| Mode | rules+llm, rule set `rules-1`, prompt `llm-4`, 3 runs |
| Model | `qwen3:8b` (8.2B, Q4_K_M), digest `500a1f067a9f782620b40bee6f7b0c89e17ae61f686b92c24933e4ca4b2b8b41` |
| Server | Ollama 0.40.26, temperature 0, context 8192 tokens, reply limit 4000 tokens, chunks of 2000 tokens with 200 of overlap |
| Split | `dev`: 70 documents, 91 pages, 690 sensitive and 399 released labels |
| Dataset SHA-256 | `8b367fe87cc02bfdad34b1b741fd5f4705bff4b68b0ab82fd2af50143a316432` |
| Commit | `8e942f9963ac9df589023145ee4e52bf5e44380d` |
| Extractor | PdfPig 0.1.16: nearest-neighbour words, Docstrum blocks, unsupervised reading order |
| Date | 2026-12-30 05:19 UTC |

The rules and the prompt were developed while looking at this split, so these numbers are optimistic. The held-out `test` split is the fair measure.

Cells with a range show the mean over the runs, then the lowest and highest run in parentheses. A single value means every run gave the same result.

## Summary

| Measure (all categories) | Rules only | Rules plus AI |
|---|---:|---:|
| Recall | 40.9% | 99.1% |
| Precision | 66.8% | 75.7% (75.6% to 76.1%) |
| F2 | 0.443 | 0.934 (0.933 to 0.935) |
| Character leak rate | 60.6% | 1.8% |
| Released values flagged | 35.1% | 51.1% (50.1% to 51.6%) |

![Bar chart of recall by category, rules only and rules plus AI. The table below has the same numbers.](rules-llm-dev.svg)

## By category

| Category | Sensitive | Recall, rules only | Recall, rules plus AI | Precision, rules only | Precision, rules plus AI | F2, rules plus AI | Leak rate, rules plus AI | Released flagged, rules plus AI |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| `SSN` Social Security number | 14 | 100.0% | 100.0% | 100.0% | 100.0% | 1.000 | 0.0% | 0.0% |
| `PHONE` Personal phone number | 115 | 100.0% | 100.0% | 59.9% | 59.9% | 0.882 | 0.0% | 100.0% |
| `EMAIL` Personal email address | 73 | 100.0% | 100.0% | 53.7% | 53.7% | 0.853 | 0.0% | 100.0% |
| `PERSON_NAME` Name of a private person | 307 | 0.0% | 100.0% | – | 84.6% (84.1% to 85.5%) | 0.965 (0.964 to 0.967) | 0.0% | 29.6% (27.5% to 30.7%) |
| `HOME_ADDRESS` Home or mailing address | 73 | 0.0% | 98.6% | – | 90.0% | 0.968 | 3.2% | 16.3% |
| `DOB` Date of birth | 38 | 100.0% | 100.0% | 100.0% | 100.0% | 1.000 | 0.0% | – |
| `DL_NUMBER` Driver's license number | 21 | 100.0% | 100.0% | 100.0% | 100.0% | 1.000 | 0.0% | – |
| `FINANCIAL_ACCT` Bank, routing or card number | 21 | 100.0% | 100.0% | 100.0% | 60.0% | 0.882 | 0.0% | – |
| `MEDICAL` Medical information | 28 | 0.0% | 82.1% | – | 95.8% | 0.846 | 21.1% | – |

## Hard cases by tag

| Tag | Sensitive | Recall, rules only | Recall, rules plus AI | Released | Released flagged, rules only | Released flagged, rules plus AI |
|---|---:|---:|---:|---:|---:|---:|
| `common-word-name` | 44 | 0.0% | 100.0% | – | – | – |
| `form-field` | 91 | 46.2% | 100.0% | 7 | 0.0% | 0.0% |
| `hyphen-break` | 3 | 0.0% | 100.0% | – | – | – |
| `hyphenated-name` | 39 | 0.0% | 100.0% | – | – | – |
| `line-wrapped` | 75 | 22.7% | 98.7% | 8 | 100.0% | 100.0% |
| `look-alike` | – | – | – | 21 | 0.0% | 0.0% |
| `official-capacity` | – | – | – | 217 | 19.4% | 40.6% (38.7% to 41.5%) |
| `page-spanning` | 7 | 0.0% | 100.0% | – | – | – |
| `public-info` | – | – | – | 161 | 60.9% | 72.1% |
| `surname-only` | 98 | 0.0% | 100.0% | – | – | – |
| `table` | 152 | 59.2% | 100.0% | 56 | 25.0% | 42.3% (37.5% to 44.6%) |
| `word-break` | 10 | 100.0% | 100.0% | 7 | 100.0% | 100.0% |

## Runs

| Run | Recall | Precision | F2 | Leak rate | Chunks | Failed | Repaired | Unlocatable values | Invalid values | Tokens in | Tokens out | Seconds |
|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| 1 | 99.1% | 76.1% | 0.935 | 1.8% | 70 | 0 | 1 | 0 | 0 | 96321 | 49728 | 414.1 |
| 2 | 99.1% | 75.6% | 0.933 | 1.8% | 70 | 0 | 1 | 0 | 0 | 96321 | 50061 | 353.9 |
| 3 | 99.1% | 75.6% | 0.933 | 1.8% | 70 | 0 | 1 | 0 | 0 | 96321 | 50061 | 353.6 |

The model runs locally, so the cost is $0. A failed chunk's values count as missed; in the application its pages are flagged for manual reading.

## Missed items

Sensitive labels that no suggestion of their category overlaps, or that are only partly covered, in at least one run.

| Label | Category | Text | Tags | Covered characters (worst run) | Runs |
|---|---|---|---|---:|---:|
| dev-004-05 | `MEDICAL` | early-stage breast cancer |  | 0 of 23 | 3 of 3 |
| dev-020-23 | `MEDICAL` | a torn rotator cuff | line-wrapped | 15 of 16 | 3 of 3 |
| dev-024-05 | `MEDICAL` | Crohn's disease |  | 0 of 14 | 3 of 3 |
| dev-028-10 | `MEDICAL` | a CPAP device at night |  | 10 of 18 | 3 of 3 |
| dev-030-23 | `MEDICAL` | carpal tunnel syndrome | line-wrapped | 0 of 20 | 3 of 3 |
| dev-037-10 | `HOME_ADDRESS` | 8209 Sycamore Lane, Cedar Grove, CA 95896 |  | 0 of 35 | 3 of 3 |
| dev-040-26 | `HOME_ADDRESS` | 4591 Arden Way, Unit 12 Riverbend, CA 95899 | page-spanning | 19 of 36 | 3 of 3 |
| dev-044-05 | `MEDICAL` | migraine with aura |  | 0 of 16 | 3 of 3 |
| dev-050-26 | `HOME_ADDRESS` | 9680 Driftwood Lane Willow Creek, CA 95894 | page-spanning | 17 of 36 | 3 of 3 |
| dev-060-26 | `HOME_ADDRESS` | 9033 Sierra Vista Lane Oak Valley, CA 95895 | page-spanning | 19 of 36 | 3 of 3 |
| dev-064-05 | `MEDICAL` | obstructive sleep apnea |  | 0 of 21 | 3 of 3 |

## False positives

Suggestions that do not overlap a sensitive label of their category, in at least one run. *HardNegative*: a labeled value that is released under the guide. *Unlabeled*: text with no label. *WrongCategory*: a sensitive value, named as another category. The rules' own false positives are counted here and listed in the rules-only report.

| Kind | Category | Found by rules | Added by AI |
|---|---|---:|---:|
| HardNegative | `EMAIL` | 63 | 0 |
| HardNegative | `HOME_ADDRESS` | 0 | 8 |
| HardNegative | `PERSON_NAME` | 0 | 58 |
| HardNegative | `PHONE` | 77 | 0 |
| Unlabeled | `FINANCIAL_ACCT` | 0 | 14 |
| Unlabeled | `MEDICAL` | 0 | 1 |

Added by the AI:

| Document | Kind | Category | Text | Labels | Runs |
|---|---|---|---|---|---:|
| dev-007 | HardNegative | `PERSON_NAME` | Braxton Bogan | dev-007-08 | 3 of 3 |
| dev-007 | HardNegative | `PERSON_NAME` | Diego Okuneva | dev-007-09 | 3 of 3 |
| dev-009 | Unlabeled | `FINANCIAL_ACCT` | AR-168965 |  | 3 of 3 |
| dev-009 | Unlabeled | `FINANCIAL_ACCT` | INV-2026-2497 |  | 3 of 3 |
| dev-010 | HardNegative | `HOME_ADDRESS` | 2057 Sierra Vista Lane, Riverbend, CA 95899 | dev-010-02 | 3 of 3 |
| dev-010 | HardNegative | `PERSON_NAME` | Kurt Kautzer | dev-010-15 | 3 of 3 |
| dev-010 | HardNegative | `PERSON_NAME` | Kurt Kautzer | dev-010-25 | 3 of 3 |
| dev-013 | HardNegative | `PERSON_NAME` | Lucie Dickens | dev-013-03 | 3 of 3 |
| dev-013 | HardNegative | `PERSON_NAME` | Lucie Dickens | dev-013-09 | 3 of 3 |
| dev-013 | HardNegative | `PERSON_NAME` | Lucie Dickens | dev-013-13 | 3 of 3 |
| dev-013 | HardNegative | `PERSON_NAME` | Lucie Dickens | dev-013-17 | 3 of 3 |
| dev-016 | HardNegative | `PERSON_NAME` | Chaya Friesen | dev-016-08 | 3 of 3 |
| dev-019 | Unlabeled | `FINANCIAL_ACCT` | AR-734548 |  | 3 of 3 |
| dev-019 | Unlabeled | `FINANCIAL_ACCT` | INV-2026-6679 |  | 3 of 3 |
| dev-020 | HardNegative | `HOME_ADDRESS` | 9006 Sycamore Lane, Unit C, Riverbend, CA 95898 | dev-020-02 | 3 of 3 |
| dev-020 | HardNegative | `PERSON_NAME` | Lonny Wolf | dev-020-15 | 3 of 3 |
| dev-020 | HardNegative | `PERSON_NAME` | Lonny Wolf | dev-020-25 | 3 of 3 |
| dev-022 | HardNegative | `HOME_ADDRESS` | 9671 Tamarack Drive, Riverbend, CA 95898 | dev-022-02 | 3 of 3 |
| dev-023 | HardNegative | `PERSON_NAME` | Raheem Lowe | dev-023-03 | 3 of 3 |
| dev-023 | HardNegative | `PERSON_NAME` | Raheem Lowe | dev-023-09 | 3 of 3 |
| dev-023 | HardNegative | `PERSON_NAME` | Raheem Lowe | dev-023-13 | 3 of 3 |
| dev-023 | HardNegative | `PERSON_NAME` | Raheem Lowe | dev-023-17 | 3 of 3 |
| dev-026 | HardNegative | `PERSON_NAME` | Benjamin Haley | dev-026-07 | 3 of 3 |
| dev-027 | HardNegative | `PERSON_NAME` | Arno Buckridge | dev-027-09 | 3 of 3 |
| dev-027 | HardNegative | `PERSON_NAME` | Bella Emmerich | dev-027-07 | 3 of 3 |
| dev-027 | HardNegative | `PERSON_NAME` | Cassie Gorczany | dev-027-03 | 2 of 3 |
| dev-027 | HardNegative | `PERSON_NAME` | Cassie Gorczany | dev-027-13 | 2 of 3 |
| dev-027 | HardNegative | `PERSON_NAME` | Cathrine Hackett | dev-027-06 | 3 of 3 |
| dev-027 | HardNegative | `PERSON_NAME` | Daryl Johns | dev-027-05 | 2 of 3 |
| dev-027 | HardNegative | `PERSON_NAME` | Edwin Nguyen | dev-027-08 | 3 of 3 |
| dev-027 | HardNegative | `PERSON_NAME` | Luisa Leannon | dev-027-02 | 2 of 3 |
| dev-027 | HardNegative | `PERSON_NAME` | Luisa Leannon | dev-027-12 | 2 of 3 |
| dev-027 | HardNegative | `PERSON_NAME` | Lulu Ratke | dev-027-04 | 2 of 3 |
| dev-029 | Unlabeled | `FINANCIAL_ACCT` | AR-498028 |  | 3 of 3 |
| dev-029 | Unlabeled | `FINANCIAL_ACCT` | INV-2026-3804 |  | 3 of 3 |
| dev-032 | HardNegative | `HOME_ADDRESS` | 9772 Magnolia Avenue, Willow Creek, CA 95894 | dev-032-02 | 3 of 3 |
| dev-033 | Unlabeled | `MEDICAL` | hurt |  | 3 of 3 |
| dev-033 | HardNegative | `PERSON_NAME` | Arely O'Hara | dev-033-03 | 3 of 3 |
| dev-033 | HardNegative | `PERSON_NAME` | Arely O'Hara | dev-033-09 | 3 of 3 |
| dev-033 | HardNegative | `PERSON_NAME` | Arely O'Hara | dev-033-13 | 3 of 3 |
| dev-033 | HardNegative | `PERSON_NAME` | Arely O'Hara | dev-033-17 | 3 of 3 |
| dev-039 | Unlabeled | `FINANCIAL_ACCT` | AR-597882 |  | 3 of 3 |
| dev-039 | Unlabeled | `FINANCIAL_ACCT` | INV-2026-3649 |  | 3 of 3 |
| dev-040 | HardNegative | `HOME_ADDRESS` | 3033 Sycamore Lane, Apt 4B, North Riverbend, CA 95897 | dev-040-02 | 3 of 3 |
| dev-040 | HardNegative | `PERSON_NAME` | Zachariah Watsica | dev-040-15 | 3 of 3 |
| dev-040 | HardNegative | `PERSON_NAME` | Zachariah Watsica | dev-040-25 | 3 of 3 |
| dev-043 | HardNegative | `PERSON_NAME` | Cedrick Ondricka | dev-043-03 | 3 of 3 |
| dev-043 | HardNegative | `PERSON_NAME` | Cedrick Ondricka | dev-043-09 | 3 of 3 |
| dev-043 | HardNegative | `PERSON_NAME` | Cedrick Ondricka | dev-043-13 | 3 of 3 |
| dev-043 | HardNegative | `PERSON_NAME` | Cedrick Ondricka | dev-043-17 | 3 of 3 |
| dev-046 | HardNegative | `PERSON_NAME` | Lexie Armstrong | dev-046-07 | 3 of 3 |
| dev-047 | HardNegative | `PERSON_NAME` | Leilani Kuphal | dev-047-09 | 3 of 3 |
| dev-047 | HardNegative | `PERSON_NAME` | Lucius Adeyemi | dev-047-08 | 3 of 3 |
| dev-049 | Unlabeled | `FINANCIAL_ACCT` | AR-862483 |  | 3 of 3 |
| dev-049 | Unlabeled | `FINANCIAL_ACCT` | INV-2026-2044 |  | 3 of 3 |
| dev-050 | HardNegative | `HOME_ADDRESS` | 4558 Sycamore Lane, Apt 210, Riverbend, CA 95898 | dev-050-02 | 3 of 3 |
| dev-050 | HardNegative | `PERSON_NAME` | Adele Johns | dev-050-15 | 3 of 3 |
| dev-050 | HardNegative | `PERSON_NAME` | Adele Johns | dev-050-25 | 3 of 3 |
| dev-053 | HardNegative | `PERSON_NAME` | Toy Mertz | dev-053-03 | 3 of 3 |
| dev-053 | HardNegative | `PERSON_NAME` | Toy Mertz | dev-053-09 | 3 of 3 |
| dev-053 | HardNegative | `PERSON_NAME` | Toy Mertz | dev-053-13 | 3 of 3 |
| dev-053 | HardNegative | `PERSON_NAME` | Toy Mertz | dev-053-17 | 3 of 3 |
| dev-057 | HardNegative | `PERSON_NAME` | Jayne Torp | dev-057-07 | 3 of 3 |
| dev-057 | HardNegative | `PERSON_NAME` | Linh McClure | dev-057-09 | 3 of 3 |
| dev-057 | HardNegative | `PERSON_NAME` | Tuan Bosco | dev-057-08 | 3 of 3 |
| dev-059 | Unlabeled | `FINANCIAL_ACCT` | AR-953292 |  | 3 of 3 |
| dev-059 | Unlabeled | `FINANCIAL_ACCT` | INV-2026-4435 |  | 3 of 3 |
| dev-060 | HardNegative | `HOME_ADDRESS` | 8847 Quail Run Court, Riverbend, CA 95898 | dev-060-02 | 3 of 3 |
| dev-060 | HardNegative | `PERSON_NAME` | Mireya Shields | dev-060-15 | 3 of 3 |
| dev-060 | HardNegative | `PERSON_NAME` | Mireya Shields | dev-060-25 | 3 of 3 |
| dev-061 | HardNegative | `PERSON_NAME` | Brittany Williamson | dev-061-03 | 3 of 3 |
| dev-061 | HardNegative | `PERSON_NAME` | Brittany Williamson | dev-061-12 | 3 of 3 |
| dev-067 | HardNegative | `PERSON_NAME` | Joy Banks | dev-067-09 | 3 of 3 |
| dev-067 | HardNegative | `PERSON_NAME` | Torrey Connelly | dev-067-08 | 3 of 3 |
| dev-068 | HardNegative | `PERSON_NAME` | Enola Thiel | dev-068-03 | 3 of 3 |
| dev-068 | HardNegative | `PERSON_NAME` | Enola Thiel | dev-068-06 | 3 of 3 |
| dev-069 | Unlabeled | `FINANCIAL_ACCT` | AR-823994 |  | 3 of 3 |
| dev-069 | Unlabeled | `FINANCIAL_ACCT` | INV-2026-2967 |  | 3 of 3 |
| dev-070 | HardNegative | `HOME_ADDRESS` | 236 Magnolia Avenue, Riverbend, CA 95898 | dev-070-02 | 3 of 3 |
| dev-070 | HardNegative | `PERSON_NAME` | Sammie Conroy | dev-070-15 | 3 of 3 |
| dev-070 | HardNegative | `PERSON_NAME` | Sammie Conroy | dev-070-25 | 3 of 3 |

The measures are defined in [the rules-only report](rules-only-dev.md#definitions). Reproduce with:

```
ollama pull qwen3:8b
dotnet run --project tools/Redactor.Eval -- --mode rules+llm --provider ollama --model qwen3:8b --runs 3 --split dev
```
