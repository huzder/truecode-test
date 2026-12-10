#!/usr/bin/env python3
"""Convert the plugin's typed acceptance catalog to a Postman collection."""

import json
import sys
from pathlib import Path


def main() -> int:
    if len(sys.argv) != 3:
        print("usage: generate_postman_collection.py CASES OUTPUT", file=sys.stderr)
        return 2
    cases = json.loads(Path(sys.argv[1]).read_text(encoding="utf-8"))
    output = Path(sys.argv[2])
    items = []
    for case in cases.get("cases", cases if isinstance(cases, list) else []):
        request = case.get("request", {})
        method = request.get("method", "GET")
        url = request.get("url", "{{baseUrl}}")
        item = {
            "name": case.get("id", case.get("name", "unnamed-acceptance-case")),
            "request": {
                "method": method,
                "header": request.get("headers", []),
                "body": request.get("body"),
                "url": url,
            },
            "event": [{
                "listen": "test",
                "script": {"type": "text/javascript", "exec": case.get("postmanTests", [
                    "pm.test('HTTP status is successful', function () {",
                    "  pm.expect(pm.response.code).to.be.below(400);",
                    "});",
                ])},
            }],
        }
        items.append(item)
    collection = {
        "info": {
            "name": "Fitness Club acceptance tests",
            "schema": "https://schema.getpostman.com/json/collection/v2.1.0/collection.json",
        },
        "variable": [{"key": "baseUrl", "value": "http://localhost:5080"}],
        "item": items,
    }
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(json.dumps(collection, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"generated {len(items)} Postman items")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
