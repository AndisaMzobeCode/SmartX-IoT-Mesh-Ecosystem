# Feedback Updates (SmartX Project)

This document shows the feedback I got from my lecturer for each part of the project, what was causing the problem in my code, how I fixed it, and how I checked the fix worked.

---

## Summary

| Phase  | Main Problem                                   | Files Changed                          | Status |
|--------|------------------------------------------------|----------------------------------------|--------|
| Part 1 | File uploads were not checked or downloadable  | `Program.cs`, `FileClassifier.cs`      | Fixed  |
| Part 2 | Recommendations were too basic                 | `PatternEngine.cs`                     | Fixed  |

---

## Part 1: File Upload Handling

### Feedback
The hardware logs and deployment photos that users upload had no checks. There was no file type validation, no size limit, no classification of files, and no way to download or decrypt a file after uploading it.

### What Was Wrong in My Code
- `Program.cs` accepted any file and saved it straight into the `Uploads/` folder.
- It never checked the file extension.
- There was no route to get the files back.

### What I Did to Fix It
1. Created a new file, `FileClassifier.cs`, which:
   - only allows certain file extensions (an allowlist)
   - rejects files bigger than **15 MB**
   - tags each file with an `AttachmentClass` so we know what kind of file it is
2. Added a new endpoint in `Program.cs`:
   `GET /api/sensors/{id}/attachments/{attachmentId}/download`
3. The endpoint uses `FileEncryptionService` (AES-256) to decrypt the file before sending it back.

### How I Tested It
| Test                                   | Expected Result | Actual Result |
|----------------------------------------|-----------------|---------------|
| Upload a valid `.json` file            | HTTP 201        | Passed        |
| Upload a valid `.log` file             | HTTP 201        | Passed        |
| Upload a file over 15 MB               | HTTP 400        | Passed        |
| Upload a disallowed `.exe` file        | HTTP 400        | Passed        |
| Upload then download the file          | Same content    | Passed        |

The last test checked that the decrypted file matched the original, so the encrypt/decrypt round trip works.

---

## Part 2: Recommendation Service

### Feedback
> "The recommendation service analyses prior activity or telemetry patterns and produces contextual suggestions. The historical reasoning is substantial but not perfect."

**Mark: 95%** (5% deducted)

### What Was Wrong in My Code
`PatternEngine.cs` had three weaknesses:
1. It only remembered one step at a time (alert → action). It could not remember a longer sequence like alert + search → command.
2. Old patterns counted just as much as new ones, even if they were not used for a long time.
3. Every action was treated the same, even if it never actually fixed the problem.

### What I Did to Fix It
1. **Sequence tracking:** The engine now records pairs of steps in a row (for example `seq:alert>>search`), so it can learn multi-step behaviour.
2. **Time decay:** Older patterns slowly lose weight. I set the half-life to **30 minutes**, so a pattern's importance halves every 30 minutes it is not seen.
3. **Reward for fixes:** If an action happened before `RecordAlertResolved()` was called, its confidence score gets a **25% boost**. This way actions that really solved a fault rank higher.

### How I Tested It
I simulated the same situation several times:

1. Moisture fault happens
2. User searches "node 05"
3. User runs `PumpOn`

After repeating this, the confidence scores showed that the actions which fixed the fault were ranked above actions that were never confirmed to work.

---

## Reflection
Both fixes came from looking at the feedback and tracing it back to the exact file causing the issue. Part 1 taught me to validate user input and not trust uploaded files. Part 2 showed me that a recommendation system needs to think about time and results, not just what happened before.