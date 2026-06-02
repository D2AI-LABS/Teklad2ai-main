from fastapi import FastAPI
from pydantic import BaseModel
from groq import Groq
from dotenv import load_dotenv
import os
import subprocess

load_dotenv()

app = FastAPI()

client = Groq(
    api_key=os.getenv("GROQ_API_KEY")
)

class UserInput(BaseModel):
    text: str


@app.get("/")
def home():
    return {
        "message": "TeklaD2AI backend running"
    }


@app.post("/generate")
def generate(data: UserInput):

    existing_model = ""

    model_path = r"F:\TeklaD2ai\output\model.json"

    if os.path.exists(model_path):
        with open(model_path, "r", encoding="utf-8") as f:
            existing_model = f.read()

    prompt = f"""
You are a Tekla Structures AI assistant.

Current Model:
{existing_model}

User Request:
{data.text}

Return ONLY valid JSON.

For creating objects use:

{{
  "action":"create",
  "elements":[
    {{
      "id":"B001",
      "type":"beam",
      "coordinates": {{
        "start":[0,0,0],
        "end":[3000,0,0]
      }},
      "profile":"D100",
      "material":"Steel_Undefined"
    }}
  ]
}}

For modifying objects use:

{{
  "action":"modify",
  "target":"B001",
  "profile":"D300"
}}

For deleting objects use:

{{
  "action":"delete",
  "target":"B001"
}}

Important:
- Return ONLY JSON
- No markdown
- No explanation
- No comments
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

    result = result.replace("```json", "")
    result = result.replace("```", "")
    result = result.strip()

    output_path = r"F:\TeklaD2ai\output_json\beam.json"

    with open(output_path, "w", encoding="utf-8") as f:
        f.write(result)

    plugin_path = (
        r"F:\TeklaD2ai\tekla_plugin\bin\Debug\net48\tekla_plugin.exe"
    )

    subprocess.run(plugin_path)

    return {
        "status": "success",
        "saved_to": output_path,
        "plugin_executed": True,
        "generated_json": result
    }