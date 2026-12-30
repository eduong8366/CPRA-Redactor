# Evaluation log: tuning the AI detector (S11)

Each change to the AI detector and its effect, in order. All of this used the `dev` split; the held-out `test` split was run once, afterwards ([comparison](comparison.md)). The decisions are explained in [ADR 0013](../adr/0013-ai-evaluation-and-tuning.md).

**Setup:** Ollama 0.40.26 on Windows with an RTX 4090, temperature 0, thinking off, a context of 8,192 tokens. Everything ran locally and cost $0. Numbers are rules plus AI over all categories unless the column says otherwise.

| Model | Size | Quantization | Digest |
|---|---|---|---|
| `qwen3:8b` | 8.2B | Q4_K_M | `500a1f067a9f` |
| `qwen3.5:9b` | 9.0B | Q4_K_M | `56671c2ab938` |
| `llama3.1:8b` | 8.0B | Q4_K_M | `46e0c10c039e` |

## 1. Prompt `llm-1` as built in S10
All 70 `dev` documents, one run, reply limit 2,000 tokens. The rules alone: recall 40.9%, precision 66.8%, leak rate 60.6%.

| Model | Recall | Precision | Leak rate | Name recall | Medical recall | Failed chunks |
|---|---:|---:|---:|---:|---:|---:|
| `qwen3:8b` | 71.3% | 71.4% | 18.9% | 38.1% | 75.0% | 0 |
| `qwen3.5:9b` | 70.6% | 73.6% | 19.8% | 38.4% | 64.3% | 2 |
| `llama3.1:8b` | 68.3% | 63.6% | 22.2% | 36.2% | 32.1% | 0 |

What the errors showed:
- **Repeats.** Almost every missed name was a later mention of someone the model had already named, often by family name alone, although the prompt asked for every occurrence.
- **Officials.** Released names were flagged: 24% with `qwen3:8b`, 16% with `qwen3.5:9b`, 50% with `llama3.1:8b`.
- **Cut-off replies.** Both failed chunks were four-page case files that reached the reply limit.
- **Confidence near 0.** The models listed released values with a confidence near 0 and a reason saying that they were not private.

`llama3.1:8b` was dropped here.

## 2. Quick checks while tuning
The first 20 `dev` documents (each template twice), one run, reply limit 4,000 tokens. These were run from work in progress and the sample is small: one medical label is 12.5 points of medical recall. They were used to choose between changes, not as results.

| Change | Model | Recall | Precision | Leak rate | Medical recall | Released names flagged |
|---|---|---:|---:|---:|---:|---:|
| `llm-1`, code finds repeats | `qwen3:8b` | 97.9% | 75.1% | 3.0% | 62.5% | 38.9% |
| | `qwen3.5:9b` | 97.9% | 73.4% | 2.9% | 62.5% | 50.0% |
| `llm-2`: fuller definitions; name each value once | `qwen3:8b` | 97.9% | 74.7% | 2.7% | 50.0% | 37.0% |
| | `qwen3.5:9b` | 98.5% | 73.2% | 2.2% | 75.0% | 53.7% |
| `llm-3`: the model says whose each value is; confidence floor of 0.5 | `qwen3:8b` | 97.9% | 75.9% | 1.3% | 87.5% | 20.4% |
| | `qwen3.5:9b` | 96.4% | 76.6% | 3.1% | 62.5% | 27.8% |
| `llm-4`: account and address definitions refined; a rule outranks the AI | `qwen3:8b` | 99.5% | 77.2% | 0.8% | 87.5% | 20.4% |

- **Finding repeats in code** was the largest gain. It also repeats mistakes: an official flagged once is now flagged at every mention.
- **`llm-2`** made little difference. Explaining the exclusions at more length did not help.
- **`llm-3`** nearly halved the flagged officials. It also exposed a merging defect: the model called an email address a bank account with more confidence than the email rule, and the rule's correct result was dropped. That cost three emails and is fixed in the next row.
- **`qwen3.5:9b`** marked the doctor in medical letters as agency staff under `llm-3` and was slower, so `qwen3:8b` was chosen.

The model, prompt `llm-4` and the code were frozen after this.
