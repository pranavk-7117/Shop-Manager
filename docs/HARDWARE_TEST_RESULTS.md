# Hardware test results

2026-12-14 - User reports Windows 7 Professional SP1 x64 with 6 GB RAM. Use the x64 USB kit dated 2026-12-14 for a fresh install. On the development PC Windows detected the TE244 and a new keyboard receiver. Chat received 60069315, 6006931560069242, 60069242 and 60069242. The joined entry needs a suffix check. Billing, exchanges and scanner diagnostics require Enter. Verify two separate scans in the application before accepting the scanner. No live transaction was made.

2026-12-13 — The x86 and x64 WPF tests passed synthetic Enter-key scanning and manual fallback with a cashier account. The test sets TextBox contents before raising each key event. Physical keyboard timing, focus, suffix configuration, disconnection and reconnection still require the iBall scanner.

Use Windows r11 or USB r9 for current trials. The app checks the selected driver ticket before sending the job. If warned, cancel and verify custom paper size, orientation, one page per sheet and 100% scale. Driver defaults can still affect output. Confirm actual alignment and barcode readability on the roll.

2026-12-13 — Use r6 for label trials. The earlier page child count check missed overlapping labels. After GM-038, six distinct eight-character barcodes decoded from 18 scan lines across three WPF pages at 203 dpi. Physical media gaps, driver scaling, registration and scanner readability still need testing. Print one two-up row with different variants, then scan each and compare the returned variant with the printed text before any larger run.

| Device | Required workflow | Result |
|---|---|---|
| iBall WBS-650MV | Product scan, unknown/repeated barcode, continuous scan, disconnect, manual entry | PHYSICAL TEST REQUIRED — device unavailable |
| TSC TE244 | Driver discovery, selection, test print, 38 × 25 mm labels, 2-up, 4,000 labels/roll, 1-inch core, alignment, barcode/cost code, multiple labels | PHYSICAL TEST REQUIRED — device unavailable |
| WPF label document generator | 38 × 25 mm labels, two across, odd final slot, Code 39 validation and requested 4,000-label/1-inch-core stock description | SOFTWARE CHECK PASS — x86/x64 smoke assertions verify the 76 × 25 mm page and two-up layout. No print job or physical alignment is claimed. |
| Development host virtual queues | Windows queue discovery and label preview | SOFTWARE CHECK PASS — OneNote, XPS, PDF and Fax queues detected; preview opened. No job was printed. |
| WPF scanner diagnostic | Manual known/repeated/unknown barcode entry | SOFTWARE CHECK PASS — manual entry responses verified. UI Automation also sent Enter after a known barcode and it entered the cart. HID scanner scan and disconnect behavior remain unverified. |
| WPF billing screen | Scanner-first cart and completed sale | SOFTWARE CHECK PASS — one isolated admin cash sale completed and stock was deducted. Enter-key behavior was simulated; no physical scanner was used. |

No physical operation is claimed. Generated print data or simulated scanner input will not count as a physical pass.
2026-12-14 - Connected development PC. Microsoft-signed catalog verified for TSC WHQL 2024.2 M-0. TE244 hardware ID matched, PnPUtil returned 0 and queue TSC TE244 on USB002 reported Normal. RAW TSPL job 2 submitted once (300 bytes, PRINT 1,1), queue drained. Estimated 3 mm horizontal and row gaps from photo, 79 x 25 mm row, Code 39 test values 90000001 and 90000002. Physical alignment and scan results pending. This does not validate the WPF 76 mm layout or the separate shop PC.


## Shop labels, 2026-12-14

Photo confirmed both native labels fit. User scanned 90000001 followed by 90000002 successfully. The new WPF design still needs a separate physical trial.
2026-12-14 - TE244 USB002 job 3 printed the approved 632 x 200 app preview as a raw TSPL bitmap. User photo shows both labels within bounds, size 95, Rs 205 and vertical 0110010. One scan returned 60069242. Both positions used identical codes, so this scan does not distinguish columns. The direct WPF driver print path and shop PC remain unverified.
