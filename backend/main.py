from pathlib import Path
import csv
import json
import os
import subprocess

from dotenv import load_dotenv
from fastapi import FastAPI, HTTPException
from fastapi.responses import FileResponse
from groq import Groq
from pydantic import BaseModel


PROJECT_ROOT = Path(__file__).resolve().parents[1]
OUTPUT_JSON_DIR = PROJECT_ROOT / "output_json"
OUTPUT_DIR = PROJECT_ROOT / "output"
MODEL_CONTEXT_PATH = OUTPUT_DIR / "model.json"
PLUGIN_PATH = PROJECT_ROOT / "tekla_plugin" / "bin" / "Debug" / "net48" / "tekla_plugin.exe"
COMMAND_PATH = OUTPUT_JSON_DIR / "beam.json"
MODEL_CSV_PATH = OUTPUT_DIR / "model.csv"
EDA_DIR = OUTPUT_DIR / "eda"

load_dotenv()

app = FastAPI()


class UserInput(BaseModel):
    text: str


@app.get("/")
def home():
    return {
        "message": "TeklaD2AI backend running",
        "project_root": str(PROJECT_ROOT),
    }


@app.post("/generate")
def generate(data: UserInput):
    api_key = os.getenv("GROQ_API_KEY")
    if not api_key:
        raise HTTPException(
            status_code=500,
            detail="GROQ_API_KEY is missing. Add it to backend/.env.",
        )

    existing_model = ""
    if MODEL_CONTEXT_PATH.exists():
        existing_model = MODEL_CONTEXT_PATH.read_text(encoding="utf-8")

    prompt = f"""
You are a Tekla Structures AI assistant.

Current Model:
{existing_model}

User Request:
{data.text}

Return ONLY valid JSON using this contract:

Create:
{{
  "action": "create",
  "elements": [
    {{
      "id": "B001",
      "type": "beam",
      "coordinates": {{
        "start": [0, 0, 0],
        "end": [3000, 0, 0]
      }},
      "profile": "D100",
      "material": "Steel_Undefined"
    }}
  ]
}}

Modify:
{{
  "action": "modify",
  "target": "B001",
  "profile": "D300"
}}

Delete:
{{
  "action": "delete",
  "target": "B001"
}}

Rules:
- target can be an exported id like B001/C001 or a Tekla guid.
- For tower structures, create a 3D frame using columns along Z, horizontal beams along X/Y, and diagonal braces where useful.
- Use millimeters for all coordinates.
- Make sure every created element has a unique id.
- Return ONLY JSON.
- No markdown, explanation, or comments.
"""

    client = Groq(api_key=api_key)
    response = client.chat.completions.create(
        model="llama-3.3-70b-versatile",
        messages=[{"role": "user", "content": prompt}],
    )

    result = response.choices[0].message.content or ""
    result = result.replace("```json", "").replace("```", "").strip()

    try:
        parsed = json.loads(result)
    except json.JSONDecodeError as exc:
        raise HTTPException(
            status_code=502,
            detail=f"Groq returned invalid JSON: {exc.msg}",
        ) from exc

    action = parsed.get("action", "create")
    if action not in {"create", "modify", "delete"}:
        raise HTTPException(
            status_code=502,
            detail=f"Unsupported action from Groq: {action}",
        )

    OUTPUT_JSON_DIR.mkdir(exist_ok=True)
    OUTPUT_DIR.mkdir(exist_ok=True)
    COMMAND_PATH.write_text(json.dumps(parsed, indent=2), encoding="utf-8")

    if not PLUGIN_PATH.exists():
        raise HTTPException(
            status_code=500,
            detail=f"Tekla plugin exe not found. Build it first: {PLUGIN_PATH}",
        )

    completed = subprocess.run(
        [str(PLUGIN_PATH)],
        cwd=str(PLUGIN_PATH.parent),
        capture_output=True,
        text=True,
    )

    if completed.returncode != 0:
        raise HTTPException(
            status_code=500,
            detail={
                "message": "Tekla plugin failed.",
                "stdout": completed.stdout,
                "stderr": completed.stderr,
            },
        )

    return {
        "status": "success",
        "saved_to": str(COMMAND_PATH),
        "model_context": str(MODEL_CONTEXT_PATH),
        "plugin_executed": True,
        "plugin_output": completed.stdout,
        "generated_json": parsed,
    }


@app.get("/model")
def get_model():
    model_data = load_model_context()
    return model_data


@app.get("/model/csv")
def export_model_csv():
    model_data = load_model_context()
    rows = model_elements_to_rows(model_data.get("elements", []))

    OUTPUT_DIR.mkdir(exist_ok=True)
    fieldnames = [
        "id",
        "guid",
        "type",
        "name",
        "beam_class",
        "profile",
        "material",
        "start_x",
        "start_y",
        "start_z",
        "end_x",
        "end_y",
        "end_z",
        "length",
    ]

    with MODEL_CSV_PATH.open("w", newline="", encoding="utf-8") as csv_file:
        writer = csv.DictWriter(csv_file, fieldnames=fieldnames)
        writer.writeheader()
        writer.writerows(rows)

    return {
        "status": "success",
        "csv_path": str(MODEL_CSV_PATH),
        "row_count": len(rows),
    }


@app.get("/model/csv/download")
def download_model_csv():
    export_model_csv()
    return FileResponse(
        path=str(MODEL_CSV_PATH),
        media_type="text/csv",
        filename="tekla_model_extract.csv",
    )


@app.get("/model/json/download")
def download_model_json():
    load_model_context()
    return FileResponse(
        path=str(MODEL_CONTEXT_PATH),
        media_type="application/json",
        filename="tekla_model_extract.json",
    )


@app.get("/model/eda")
def model_eda():
    model_data = load_model_context()
    rows = model_elements_to_rows(model_data.get("elements", []))
    return build_eda(rows)


@app.get("/model/eda/export")
def export_model_eda():
    model_data = load_model_context()
    rows = model_elements_to_rows(model_data.get("elements", []))
    eda = build_eda(rows)

    EDA_DIR.mkdir(exist_ok=True)

    write_key_value_csv(
        EDA_DIR / "summary.csv",
        {
            "total_objects": eda["total_objects"],
            "total_length": eda["length"]["total"],
            "min_length": eda["length"]["min"],
            "max_length": eda["length"]["max"],
            "average_length": eda["length"]["average"],
            "min_x": value_from_box(eda, "min", "x"),
            "min_y": value_from_box(eda, "min", "y"),
            "min_z": value_from_box(eda, "min", "z"),
            "max_x": value_from_box(eda, "max", "x"),
            "max_y": value_from_box(eda, "max", "y"),
            "max_z": value_from_box(eda, "max", "z"),
            "size_x": value_from_box(eda, "size", "x"),
            "size_y": value_from_box(eda, "size", "y"),
            "size_z": value_from_box(eda, "size", "z"),
            "base_area_xy": eda["areas"]["base_area_xy"],
            "front_area_xz": eda["areas"]["front_area_xz"],
            "side_area_yz": eda["areas"]["side_area_yz"],
        },
    )

    write_counts_csv(EDA_DIR / "counts_by_type.csv", "type", eda["counts_by_type"])
    write_counts_csv(EDA_DIR / "counts_by_profile.csv", "profile", eda["counts_by_profile"])
    write_counts_csv(EDA_DIR / "counts_by_material.csv", "material", eda["counts_by_material"])
    write_length_by_type_csv(EDA_DIR / "length_by_type.csv", rows)

    return {
        "status": "success",
        "eda_folder": str(EDA_DIR),
        "files": [
            str(EDA_DIR / "summary.csv"),
            str(EDA_DIR / "counts_by_type.csv"),
            str(EDA_DIR / "counts_by_profile.csv"),
            str(EDA_DIR / "counts_by_material.csv"),
            str(EDA_DIR / "length_by_type.csv"),
        ],
    }


@app.get("/model/eda/summary/download")
def download_eda_summary():
    export_model_eda()
    summary_path = EDA_DIR / "summary.csv"
    return FileResponse(
        path=str(summary_path),
        media_type="text/csv",
        filename="tekla_eda_summary.csv",
    )


def build_eda(rows):
    lengths = [row["length"] for row in rows if isinstance(row["length"], (int, float))]
    types = count_by(rows, "type")
    profiles = count_by(rows, "profile")
    materials = count_by(rows, "material")

    points = []
    for row in rows:
        points.append((row["start_x"], row["start_y"], row["start_z"]))
        points.append((row["end_x"], row["end_y"], row["end_z"]))

    bounding_box = None
    if points:
        xs = [point[0] for point in points]
        ys = [point[1] for point in points]
        zs = [point[2] for point in points]
        bounding_box = {
            "min": {"x": min(xs), "y": min(ys), "z": min(zs)},
            "max": {"x": max(xs), "y": max(ys), "z": max(zs)},
            "size": {
                "x": max(xs) - min(xs),
                "y": max(ys) - min(ys),
                "z": max(zs) - min(zs),
            },
        }

    size = bounding_box["size"] if bounding_box else {"x": 0, "y": 0, "z": 0}

    return {
        "total_objects": len(rows),
        "counts_by_type": types,
        "counts_by_profile": profiles,
        "counts_by_material": materials,
        "length": {
            "total": round(sum(lengths), 2) if lengths else 0,
            "min": min(lengths) if lengths else 0,
            "max": max(lengths) if lengths else 0,
            "average": round(sum(lengths) / len(lengths), 2) if lengths else 0,
        },
        "bounding_box": bounding_box,
        "areas": {
            "base_area_xy": round(size["x"] * size["y"], 2),
            "front_area_xz": round(size["x"] * size["z"], 2),
            "side_area_yz": round(size["y"] * size["z"], 2),
        },
    }


def load_model_context():
    if not MODEL_CONTEXT_PATH.exists():
        raise HTTPException(
            status_code=404,
            detail="No exported Tekla model found yet. Run /generate first.",
        )

    try:
        return json.loads(MODEL_CONTEXT_PATH.read_text(encoding="utf-8"))
    except json.JSONDecodeError as exc:
        raise HTTPException(
            status_code=500,
            detail=f"Exported model JSON is invalid: {exc.msg}",
        ) from exc


def model_elements_to_rows(elements):
    rows = []
    for element in elements:
        coordinates = element.get("coordinates", {})
        start = coordinates.get("start", [0, 0, 0])
        end = coordinates.get("end", [0, 0, 0])

        rows.append(
            {
                "id": element.get("id", ""),
                "guid": element.get("guid", ""),
                "type": element.get("type", ""),
                "name": element.get("name", ""),
                "beam_class": element.get("beam_class", ""),
                "profile": element.get("profile", ""),
                "material": element.get("material", ""),
                "start_x": number_at(start, 0),
                "start_y": number_at(start, 1),
                "start_z": number_at(start, 2),
                "end_x": number_at(end, 0),
                "end_y": number_at(end, 1),
                "end_z": number_at(end, 2),
                "length": element.get("length", 0),
            }
        )

    return rows


def number_at(values, index):
    try:
        return values[index]
    except (IndexError, TypeError):
        return 0


def count_by(rows, field):
    counts = {}
    for row in rows:
        value = row.get(field) or "unknown"
        counts[value] = counts.get(value, 0) + 1
    return counts


def value_from_box(eda, section, axis):
    box = eda.get("bounding_box")
    if not box:
        return 0
    return box[section][axis]


def write_key_value_csv(path, values):
    with path.open("w", newline="", encoding="utf-8") as csv_file:
        writer = csv.writer(csv_file)
        writer.writerow(["metric", "value"])
        for key, value in values.items():
            writer.writerow([key, value])


def write_counts_csv(path, label, counts):
    with path.open("w", newline="", encoding="utf-8") as csv_file:
        writer = csv.writer(csv_file)
        writer.writerow([label, "count"])
        for key, value in counts.items():
            writer.writerow([key, value])


def write_length_by_type_csv(path, rows):
    totals = {}
    counts = {}

    for row in rows:
        object_type = row.get("type") or "unknown"
        length = row.get("length") or 0
        totals[object_type] = totals.get(object_type, 0) + length
        counts[object_type] = counts.get(object_type, 0) + 1

    with path.open("w", newline="", encoding="utf-8") as csv_file:
        writer = csv.writer(csv_file)
        writer.writerow(["type", "count", "total_length", "average_length"])
        for object_type, total_length in totals.items():
            count = counts[object_type]
            writer.writerow(
                [
                    object_type,
                    count,
                    round(total_length, 2),
                    round(total_length / count, 2),
                ]
            )
