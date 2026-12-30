import re
import requests

PROWLARR_URL = "http://localhost:9696"
API_KEY = "2770463801df420ea27ae04f0f1224b8"

def extract_version(release_title):
    # Matches version strings like "v1 23", "v1.2.3", "v1 2 1", or "v131072"
    match = re.search(r"\bv(\d+(?:[\s._]\d+)*)\b", release_title, re.IGNORECASE)
    if not match:
        return (0,)
    # Split numbers by space, dot, or underscore into a tuple of ints: "1 23" -> (1, 23)
    parts = re.split(r"[\s._]+", match.group(1).strip())
    return tuple(int(p) for p in parts if p.isdigit())

with open("updates.txt", "r", encoding="utf-8") as f:
    lines = [line.strip() for line in f if line.strip()]

headers = {"X-Api-Key": API_KEY}

for line in lines:
    match = re.match(r"^(.*?)\s*\[([0-9A-Fa-f]{16})\].*?->\s*\[v(\d+)\]", line)
    if not match:
        continue
    title, title_id, target_ver = match.groups()
    
    # Search only Console/NDS (category 1010)
    resp = requests.get(
        f"{PROWLARR_URL}/api/v1/search",
        params={
            "query": f"{title} Update",
            "categories": 1010,
            "type": "search"
        },
        headers=headers
    )
    results = resp.json()
    
    # Filter for active seeders and exclude DLC-only releases if needed
    valid = [r for r in results if r.get("seeders", 0) > 0]
    
    # Sort by: 1) has "NSW", 2) highest parsed version tuple, 3) most seeders
    valid.sort(
        key=lambda r: (
            "nsw" in r.get("title", "").lower(),
            extract_version(r.get("title", "")),
            r.get("seeders", 0)
        ),
        reverse=True
    )
    
    print(f"\n=== {title} (Need v{target_ver}) ===")
    if not valid:
        print("  No Console/NDS update matches found.")
        continue

    for r in valid[:3]:
        ver_tuple = extract_version(r.get("title", ""))
        print(f"  - {r.get('title')} [Parsed: {ver_tuple}] ({r.get('size', 0) / (1024**2):.1f} MB) | Seeders: {r.get('seeders')}")

    best = valid[0]
    print(f"  -> Sending latest version to qBittorrent: {best.get('title')}")
    
    grab = requests.post(
        f"{PROWLARR_URL}/api/v1/search",
        json={"guid": best["guid"], "indexerId": best["indexerId"]},
        headers=headers
    )
    if grab.status_code in (200, 201):
        print("  -> Sent successfully!")
    else:
        print(f"  -> Failed to send: {grab.status_code} {grab.text}")
