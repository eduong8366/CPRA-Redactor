# ADR 0013: Evaluating the AI detector on a local model, and what the evaluation changed

- **Status:** Accepted
- **Date:** 2026-12-29

## Context
S10 built the AI detector (ADR 0012) but no real model had run. S11 measures it. The project spends nothing, so the evaluation uses a free local model through Ollama instead of the hosted model the original plan named. The evaluation must show what the AI adds to the rules, how much results vary between runs, and what it gets wrong, without tuning on the documents it is finally judged by.

## Decisions

### How it is measured
- `tools/Redactor.Eval --mode rules+llm` runs the application's own detector (`ChatContextualDetector`, the same HTTP pipeline, chunking, repair, locating and merging) after the rules, and scores the merged result with the scorer from ADR 0008. The rules alone are scored on the same documents, so one report holds both sides.
- **Three runs, no cache.** Replies are not reused between runs, because a cached reply would make every run identical and the range meaningless. Reports give the mean and the lowest and highest run.
- Each report records the model tag, digest, size and quantization, the Ollama version, the prompt version, the token limits, the dataset hash and the commit the run started from.
- **The Fake provider is refused.** It answers from the dev labels.
- Tuning used `dev` only. `test` needs `--allow-test`, cannot be combined with `--limit`, and was run once, after the prompt, the model and the code were frozen.
- `--trace` writes excerpts and replies to a file for error analysis. It exists only in the evaluation tool, for the synthetic data. The application still never records them.

### Model: `qwen3:8b`
Three models of the 8B class were compared on `dev` ([evaluation log](../eval/eval-log.md)). `llama3.1:8b` flagged about half of the officials' names. `qwen3.5:9b` was close to `qwen3:8b`, but slower, and with the later prompts it marked patients' doctors as agency staff. Thinking is turned off (`Llm:Ollama:Think`), because thinking tokens count against the reply limit.

### What the evaluation changed in the detector
1. **Code finds the repeats** (`RepeatFinder`). Models reported a person once and passed over later mentions, above all a family name used alone. This was nearly every missed name. An exact repeat needs no model, so once a value is named, each other exact occurrence in the document becomes a suggestion with the same reason and confidence. The family name of a full name is searched too, matching letter case and whole words.
2. **The model says whose a value is.** Told not to report officials, models reported them anyway, and sometimes argued with themselves in the reason. The schema now has `whose`: `private`, `agency` or `public`. The model labels every value, and code keeps the private ones.
3. **A confidence floor of 0.5.** The prompt defines confidence as how likely a reviewer is to redact the value. Models gave released values a confidence near 0, and those had become suggestions.
4. **A rule outranks the AI** in `SpanMerger`. A more confident wrong category from the model had replaced an email the rule had found.
5. **Reply limit of 4,000 tokens** (was 2,000). Dense four-page documents were cut off, failed, and were flagged as incomplete.

The prompt is now `llm-4`. Its wording stays general and names no template, but it was tuned while looking at `dev` errors.

## Consequences
- The AI adds suggestions; it does not remove the rules' false positives. The rules still flag every office phone number and staff email, even when the model says `agency`. Using that answer to mark or lower those suggestions is a possible next step, and it must not hide them: a wrong `agency` would then hide a private number.
- Values the model marks as `agency` or `public`, or doubts, are dropped without a count on the review screen. A wrong label is a miss like any other, which is one reason a person still reads the document.
- Searching for a family name alone can flag an unrelated person or a capitalized word ("Price"). That costs a click; a missed name is a disclosure.
- The results hold for this model, this quantization and synthetic documents from ten templates. The test documents come from the same templates and the same pools of sentences as `dev`, with other values. The held-out result therefore shows that the detector was not fitted to particular values. It does **not** show how it does on new kinds of document or new wording. Real records will be harder.
- A hosted model was not measured. The interface allows it if spending is approved later.
