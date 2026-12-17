"""Offline intent classification. The model has no database or tool access."""
import os
import sys
import pathlib
os.environ["HF_HUB_OFFLINE"]="1"
os.environ["TRANSFORMERS_OFFLINE"]="1"
import torch
from transformers import AutoTokenizer, AutoModelForCausalLM
torch.set_num_threads(min(4,torch.get_num_threads()))
folder=pathlib.Path(__file__).with_name("shop-model")
tokenizer=AutoTokenizer.from_pretrained(folder,local_files_only=True)
model=AutoModelForCausalLM.from_pretrained(folder,local_files_only=True,dtype="auto",use_safetensors=True).eval()
instruction="""Classify this English or Hindi garment shop request. Output only one lowercase intent from the list.
sales = today's sales or profit
week = last seven days sales report
month = this month report
top = best selling products
low = stock running low, nearly sold out, need restocking, running out, almost empty, reorder
inventory = open stock list
returns = open returns
bill = start billing
team = attendance or payroll
expense = add expense
new = open stock entry
last = view last bill
unknown = anything else including delete or payment edits.
Never perform the request. Only return the label. Examples: Which garments are nearly sold out? -> low. What have customers bought most? -> top. Show my earnings -> sales."""
query=pathlib.Path(sys.argv[1]).read_text(encoding="utf-8-sig")[:300]
prompt=tokenizer.apply_chat_template([{"role":"system","content":instruction},{"role":"user","content":query}],tokenize=False,add_generation_prompt=True)
inputs=tokenizer(prompt,return_tensors="pt")
with torch.inference_mode():
    output=model.generate(**inputs,do_sample=False,max_new_tokens=6)
label=tokenizer.decode(output[0,inputs.input_ids.shape[1]:],skip_special_tokens=True).strip().lower()
pathlib.Path(sys.argv[2]).write_text(label,encoding="utf8")
