from fastapi import FastAPI
from pydantic import BaseModel
from groq import Groq
from dotenv import load_dotenv
import os

Load environment variables

load_dotenv()

app = FastAPI()

Groq Client

client = Groq(
api_key=os.getenv("GROQ_API_KEY")
)

Request Model

class UserInput(BaseModel):
text: str

Home Route

@app.get("/")
def home():
return {
"message": "TeklaD2AI backend running"
}

Generate Tekla JSON

@app.post("/generate")
def generate(data: UserInput):

existing_model = ""

# Read latest exported model if available
model_path = r"F:\TeklaD2ai\output\model.json"

if os.path.exists(model_path):
    with open(model_path, "r", encoding="utf-8") as f:
        existing_model = f.read()

prompt = f"""

You are a Tekla Structures JSON generator.

Current Model:
{existing_model}

User Request:
{data.text}

Generate ONLY valid JSON.

Required format:

{{
"elements": [
{{
"id": "B001",
"type": "beam",
"coordinates": {{
"start": [0,0,0],
"end": [3000,0,0]
}},
"profile": "D100",
"material": "Steel_Undefined"
}}
]
}}
"""

response = client.chat.completions.create(
    model="llama-3.3-70b-versatile",
    messages=[
        {
            "role": "user",
            "content": prompt
        }
    ]
)

result = response.choices[0].message.content

# Remove markdown if AI returns it
result = result.replace("```json", "")
result = result.replace("```", "")
result = result.strip()

# Save JSON for Tekla plugin
output_path = r"F:\TeklaD2ai\output_json\beam.json"

with open(output_path, "w", encoding="utf-8") as f:
    f.write(result)

return {
    "status": "success",
    "saved_to": output_path,
    "generated_json": result
}
