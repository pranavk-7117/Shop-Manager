# Shop assistant

Open Assistant, type a short request and press Send. Try these on sample records.

- Stock of Formal Pant lists up to six matches with size, colour, quantity and selling price.
- Sales today, Low stock and Top sellers use the signed-in shop's records.
- Returns opens the dated bill list. Choose a sale and item, then confirm the return.
- 1 formal pant size 36 black cost 445 selling 999 prepares an editable draft.
- Last bill cash to UPI requires approval. It corrects the recorded payment method only. No money is moved.

## Optional local models on the development computer

Choose English or Hindi, click Speak, then Stop. Check the transcript before sending, especially quantities, sizes and prices. The demo uses Python 3.11 under the user's LocalAppData Programs folder, openai-whisper, NumPy and CPU PyTorch. Keep voice.py and the verified Whisper small.pt beside the executable. The base.pt fallback is also supported. The optional intent.py worker uses Transformers and the local shop-model folder containing Qwen2.5-1.5B-Instruct and its tokenizer. This worker can take time to start. It chooses among supported tasks when the built-in phrases do not match. It cannot run arbitrary commands.

The Windows 7 USB kits support typed rules without these optional models. Keep the models and demo records out of production update archives.
