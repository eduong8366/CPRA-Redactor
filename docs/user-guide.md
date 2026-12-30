# User guide

For records staff and supervisors. To install and start the application, see [Run locally](../README.md#run-locally).

> The software suggests; you decide. It misses things and it flags things that should be public, so **read the whole document**. Its suggestions are not legal advice. Use synthetic documents only.

## Staff: from request to review

**1. Create the request.** Choose *Requests*, then *New request*. Describe the records and enter the date received. The form shows the date the determination is due.

**2. Upload the PDF.** Open the request and upload the file under *Documents*. It needs a text layer: scans are refused, as are files over 10 MB or 30 pages and files with a password. Processing takes from a few seconds to a few minutes, and you can leave the page.

**3. Decide each suggestion.** Open the document. Select an item to see the text, who found it and why. The next pending item is selected after each decision.

| Key, in the list | Does |
|---|---|
| ↑ ↓ Home End | Move between items |
| A | Accept: the text will be removed from the released copy |
| R | Reject: the text stays public |
| U | Undo a decision |

The buttons do the same, and *Accept all occurrences* also accepts the repeats of a value. *Keyboard shortcuts* lets you change the keys or turn them off. *Page images* shows the marks on the page.

**4. Add what was missed.** Read the document from start to end. Under *Add a redaction*, search for the text, tick the matches and choose a category. For a signature or a photo, choose *Page images* and *Draw a redaction box*.

**5. If you see "AI detection incomplete"**, the AI did not check the pages listed. Read them with extra care, add what is needed, then press *I have read page…*. You cannot submit before that. If nothing is decided yet, you can fix the cause and press *Check this document again* instead.

**6. Submit.** When nothing is pending, press *Submit for approval*. The decisions are then locked. If a supervisor returns the document, the comment appears on the same page and you can change your decisions.

## Supervisors: approve and release

**1. Check the review.** Open the document and look at the decisions, rejected items included. You cannot approve a review that you submitted yourself.

**2. Approve or return.** To return it, write what should change. Returning also works after approval or export, and it withdraws the exported file.

**3. Export.** Press *Export the redacted PDF*. The accepted text is removed from the file, not covered, and nine checks run on the result. **The download appears only if all of them pass.** If one fails, the report names it. Return the document to fix the redactions, or export again.

Supervisors can also:
- extend a deadline once, with a reason, on the request's page. The application does not send the notice that the requester must receive;
- change the *Holidays* that deadlines skip. Deadlines already calculated stay as they are;
- read the *Audit log* and press *Verify audit chain* to check that nobody altered it;
- delete a document.

## Good to know
- **Documents are deleted 7 days after upload**, with their text, decisions and exports. Download the export before then.
- **Someone else changed this item**: reload the page and decide again. Nothing was overwritten.
- **Names and addresses are never suggested**: the AI is off or not available. *System status* says which.
- **Processing failed**: the page says why and offers *Process again*.
