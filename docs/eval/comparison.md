# Rules only against rules plus AI

How much does the AI detector add to the pattern rules, and what does it get wrong? These are the results on the held-out `test` split, run once after the model, the prompt and the code were frozen.

> **What these numbers are.** They are for a local open model, `qwen3:8b` (8.2B parameters, Q4_K_M), run through Ollama at no cost, not for a hosted model. The 30 documents are synthetic and come from the same ten templates as the documents used for tuning, with other values. The result shows that the detector was not fitted to particular values. It does not show how it would do on real records or on new kinds of document.

## Result
The AI finds most of what the rules cannot: with it, 97.6% of the sensitive values are suggested instead of 41.3%. It does not make review optional. In one of the 30 documents it missed the main person's name completely.

| Measure | Rules only | Rules plus AI |
|---|---:|---:|
| Recall: sensitive values suggested | 41.3% | **97.6%** |
| Character leak rate: what would be released if exactly the suggestions were redacted | 60.1% | **2.6%** |
| Precision: suggestions that are right | 67.2% | 76.1% (75.9% to 76.3%) |
| F2 (recall counts four times as much) | 0.448 | 0.924 (0.923 to 0.924) |
| Values to release, flagged by mistake | 34.9% | 48.5% (47.9% to 49.1%) |

Mean of three runs, with the lowest and highest run in parentheses; a single number means that all three runs agreed. 293 sensitive and 169 released values. No model call failed and no value the model named was missing from the text.

![Bar chart of recall by category on the test split, rules only and rules plus AI. The table below has the same numbers.](rules-llm-test.svg)

## By category

| Category | Sensitive values | Recall, rules only | Recall, rules plus AI | Precision, rules only | Precision, rules plus AI | Leak rate, rules plus AI |
|---|---:|---:|---:|---:|---:|---:|
| Name of a private person | 129 | 0.0% | 96.9% | – | 86.2% | 2.5% |
| Home or mailing address | 31 | 0.0% | 100.0% | – | 85.4% (83.8% to 88.6%) | 3.0% |
| Medical information | 12 | 0.0% | 75.0% | – | 100.0% | 22.3% |
| Personal phone number | 49 | 100.0% | 100.0% | 59.8% | 59.8% | 0.0% |
| Personal email address | 32 | 100.0% | 100.0% | 55.2% | 55.2% | 0.0% |
| Date of birth | 16 | 100.0% | 100.0% | 100.0% | 100.0% | 0.0% |
| Social Security number | 6 | 100.0% | 100.0% | 100.0% | 100.0% | 0.0% |
| Driver's license number | 9 | 100.0% | 100.0% | 100.0% | 100.0% | 0.0% |
| Bank, routing or card number | 9 | 100.0% | 100.0% | 100.0% | 61.4% (60.0% to 64.3%) | 0.0% |

Some categories are small. With 12 medical values, one value is more than 8 points of recall.

## What was missed
- **One patient, everywhere.** In `test-028`, a medical letter, the patient's name was missed at all four mentions in every run. Code finds the repeats of a name, but only once the model has named it.
- **Three conditions** in personnel memos ("migraine with aura", "rheumatoid arthritis", "asthma"), and half of the phrase "a CPAP device at night".
- **Two addresses that continue on the next page** were only partly covered. They count as found in the recall above, because a suggestion overlaps them; the leak rate counts the part left out.

## What was flagged by mistake
- **59 office phone numbers and staff emails**, all from the rules, which cannot tell an office's number from a resident's. The AI does not remove them.
- **20 mentions of released names**, mostly city staff and commissioners. An employee flagged once is flagged at each mention.
- **Invoice and customer numbers** suggested as bank accounts, and a few permit or complaint sites and clinic names suggested as home addresses.

Each of these costs a reviewer a click. A miss can release private information, which is why the detector leans toward flagging.

## Tuning and `dev`

| Split | Recall | Precision | Leak rate |
|---|---:|---:|---:|
| `dev` (70 documents, used for tuning) | 99.1% | 75.7% | 1.8% |
| `test` (30 documents, held out) | 97.6% | 76.1% | 2.6% |

The result on `test` is a little worse, as expected. The first version of the detector had a recall of 71.3% on `dev`. Most of the gain came from code, not from the prompt: finding the later mentions of a name the model had already given. The steps are in the [evaluation log](eval-log.md), and the reasons in [ADR 0013](../adr/0013-ai-evaluation-and-tuning.md).

## Full reports
- [`test`, rules plus AI](rules-llm-test.md): every miss and false positive, the hard cases by tag, and the model's exact version.
- [`dev`, rules plus AI](rules-llm-dev.md)
- [`dev`, rules only](rules-only-dev.md), with the definitions of the measures
