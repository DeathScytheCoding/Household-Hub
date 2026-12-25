# Sprint: Knowledge Base Images and Files

Backlog item P1-07, second slice. It builds on [Knowledge Base Pages and Links](knowledge-base-pages-and-links.md).

## Decisions

- **Storage:** file contents live in a separate folder, the `page_files` volume, not in the database. Chosen by the product owner on 2026-12-24.
- **Limits:** 10 MB per file and 2 GB for the household.
- **Types:** JPEG, PNG, WebP, GIF, and PDF, recognized from the file's leading bytes. SVG and HTML are refused.
- **Backups:** `scripts/db_backup.py` backs up and restores the database and the folder together, as two encrypted archives with matching names. File cleanup pauses while a backup runs, so both archives match.
- **Deletion:** removing a file, deleting its page, or purging its owner's account deletes the contents. Older backups still hold them.
- **Photo details:** location, camera, and editing details are removed from images on upload. The picture is not re-encoded. Extra pictures or video that phones append to a photo are removed too, because they can hold the location again.
- **Scanning:** none for now. A scanner needs more memory than the rest of the app.

## Delivered

- Upload, open, and remove files from a saved page. Images can also be placed in the page text from the editor.
- Every file request checks that the member can open the page it belongs to. Images are shown in the browser and PDFs are downloaded.
- Migration `008` adds the file records. A database trigger queues each deleted record, so contents are also deleted when a page or account is removed. A failed deletion is retried every five minutes.
- Uploads are streamed to the folder. The app-wide 16 KB request limit still applies everywhere else.

## Not included

- Uploading several files at once, smaller preview copies of images, and HEIC photos.
- Removing details from PDFs. A PDF made from photos can still hold their locations.
- Searching by file name or inside PDFs.

## Verification record

- The authorization, page markup, and file type checks passed.
- `tests/HouseholdHub.Integration.ps1` passed against a fresh disposable database, covering size and storage limits, disguised files, forged requests, access through another page, removal, and page deletion.
- `tests/BackupRestore.Integration.py` restored the database and files, and refused a damaged files archive without changing anything.
- Photo detail removal was checked in Chromium with generated JPEG, PNG, WebP, and GIF files. The pictures were unchanged, the locations were gone, and each was shown the same way up as its original.
- These local runs used stand-in images; CI builds the production images.
- Desktop and 390px layouts were reviewed in Chromium. iPhone Safari was not tested.
