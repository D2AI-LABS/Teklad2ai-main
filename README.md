# TeklaD2AI

TeklaD2AI converts natural language instructions into Tekla Structures model updates.

## Workflow

```text
User query
-> FastAPI backend
-> Groq LLM
-> Structured JSON command
-> Tekla C# plugin
-> Tekla model creation/modification
-> Exported model JSON
-> CSV and EDA outputs
```

## Project Structure

```text
backend/
  main.py              FastAPI app, Groq call, CSV/EDA/download endpoints
  requirements.txt     Python dependencies
  .env.example         Example environment file

tekla_plugin/
  Program.cs           Tekla Structures plugin console app
  tekla_plugin.csproj  .NET Framework 4.8 project

output/                Generated model JSON, CSV, and EDA files
output_json/           Generated command JSON for the plugin
```

`output/`, `output_json/`, `.env`, `bin/`, and `obj/` are ignored by Git.

## Requirements

- Windows
- Tekla Structures 2026 installed
- Tekla model open before running `/generate`
- Python 3.10+
- .NET SDK with .NET Framework 4.8 build support
- Groq API key

## Setup

Create the backend environment file:

```powershell
cd F:\teklad2ai-main\backend
copy .env.example .env
```

Add your Groq key in `backend\.env`:

```env
GROQ_API_KEY=your_real_groq_key_here
```

Install Python dependencies:

```powershell
cd F:\teklad2ai-main\backend
pip install -r requirements.txt
```

Build the Tekla plugin:

```powershell
cd F:\teklad2ai-main\tekla_plugin
dotnet build
```

Run the backend:

```powershell
cd F:\teklad2ai-main\backend
python -m uvicorn main:app --reload
```

Open FastAPI docs:

```text
http://127.0.0.1:8000/docs
```

## Example Prompt

Use `POST /generate` with:

```json
{
  "text": "Create a simple 3D steel tower structure. Make it 6000 mm tall, 3000 mm wide in X direction, and 3000 mm wide in Y direction. Use four vertical columns at the corners, horizontal beams at bottom, middle, and top levels, and diagonal braces on all sides. Use profile D100 and material Steel_Undefined."
}
```

## API Endpoints

- `POST /generate` creates, modifies, or deletes Tekla members from a text prompt.
- `GET /model` returns the latest exported Tekla model JSON.
- `GET /model/csv` creates `output/model.csv`.
- `GET /model/csv/download` downloads the model CSV.
- `GET /model/json/download` downloads the model JSON.
- `GET /model/eda` returns EDA summary in the browser.
- `GET /model/eda/export` creates EDA CSV files in `output/eda`.
- `GET /model/eda/summary/download` downloads the EDA summary CSV.
- `GET /model/graph` returns NetworkX graph connectivity analysis.
- `GET /model/graph/export` creates an interactive network graph in `output/graph`.
- `GET /model/graph/html/download` downloads the interactive graph HTML.

## Extracted Data

The CSV includes:

- object id and Tekla GUID
- type, name, class
- profile and material
- start/end X, Y, Z coordinates
- member length

The EDA output includes:

- total object count
- counts by type/profile/material
- total, minimum, maximum, and average member length
- X/Y/Z bounding box
- base area, front elevation area, and side elevation area

The network graph output shows:

- joints as nodes
- beams, columns, and braces as edges
- connected member count per joint
- connected components
- highly connected joints
- hover details for coordinates and member properties

## Notes

The current MVP supports Tekla beam objects used as beams, columns, and diagonal braces.
Future work can add plates, bolts, connections, reports, and true steel surface-area calculations from profile properties.
