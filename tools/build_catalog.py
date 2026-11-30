# -*- coding: utf-8 -*-
"""Generate the built-in catalog JSON from the example spreadsheet.

The source workbook hides prices in the item dictionary ("цена скрыта"), but the
worksheet "Контрольные бюджеты" contains real reference budgets. We build a demo
price list from realistic market values; the C# app calibrates that demo list so
a reference 120 m2 configuration matches the control budget.
"""
import json
import os
import openpyxl

SRC = 'images_1787898134995-d02bd918d44f-e6ae4267d31516983cb51.xlsx'
OUT = 'FrameCalc/Data/catalog.json'

# Base demo prices in RUB. Key = item ID from the source sheet.
# Percent positions store the percentage value (e.g. 5.5 means 5.5%).
P = {
    1: 25000, 2: 45000, 3: 35000, 4: 120000, 5: 25000, 6: 150, 7: 3500,
    8: 12000, 9: 15000, 10: 12000, 11: 3500,
    12: 350, 13: 90, 14: 110, 15: 850, 16: 1250, 17: 12000, 18: 2500,
    19: 4200, 20: 5200, 21: 7800, 22: 950, 23: 950000, 24: 1650000,
    25: 4500, 26: 2100000, 27: 5200, 28: 550, 29: 900, 30: 1900, 31: 1800,
    32: 22000, 33: 19000, 34: 850, 35: 1150, 36: 1500, 37: 1900,
    38: 45000, 39: 35000, 40: 1900, 41: 950, 42: 350, 43: 450,
    44: 5200, 45: 6200, 46: 3800, 47: 45000, 48: 120, 49: 150, 50: 1800,
    51: 280, 52: 380, 53: 550, 54: 130, 55: 120,
    56: 950, 57: 320, 58: 850, 59: 1250, 60: 1650, 61: 550, 62: 650,
    63: 650, 64: 350, 65: 750, 66: 400, 67: 2800, 68: 900, 69: 420000,
    70: 1650, 71: 2450, 72: 2350, 73: 2350, 74: 350, 75: 550, 76: 850, 77: 450,
    78: 8500, 79: 45000, 80: 45000, 81: 55000, 82: 18000, 83: 320000,
    84: 550, 85: 420, 86: 650, 87: 600, 88: 1100, 89: 350, 90: 1800,
    91: 1400, 92: 750, 93: 1200, 94: 450, 95: 3200, 96: 5400, 97: 8900,
    98: 35000, 99: 45000, 100: 25000, 101: 85000, 102: 180000, 103: 120000,
    104: 65000, 105: 85000, 106: 45000, 107: 35000, 108: 120000,
    109: 320000, 110: 45000, 111: 120000, 112: 65000, 113: 230000,
    114: 450000, 115: 120000, 116: 180000, 117: 750000,
    118: 180000, 119: 85000, 120: 85000, 121: 85000, 122: 180000,
    123: 65000, 124: 320000,
    125: 45000, 126: 180000, 127: 85000, 128: 65000, 129: 350000,
    130: 6500, 131: 85000, 132: 9500, 133: 5500, 134: 1800, 135: 350,
    136: 25000, 137: 18000, 138: 25000, 139: 5.5, 140: 2.0, 141: 25000, 142: 7.0,
    143: 47500, 144: 55000, 145: 68000,
}

wb = openpyxl.load_workbook(SRC, data_only=True)
ws = wb['Справочник затрат']
items = []
for row in ws.iter_rows(min_row=2, values_only=True):
    if row[0] is None:
        continue
    item_id = int(row[0])
    base = P.get(item_id)
    if base is None:
        continue
    is_percent = '%' in str(row[5] or '')
    items.append({
        'id': item_id,
        'section': str(row[1] or '').strip(),
        'subsection': str(row[2] or '').strip(),
        'name': str(row[3] or '').strip(),
        'type': str(row[4] or '').strip(),
        'unit': str(row[5] or '').strip(),
        'min': round(base * (0.88 if not is_percent else 0.85), 2),
        'base': base,
        'max': round(base * (1.18 if not is_percent else 1.20), 2),
        'status': str(row[9] or '').strip(),
        'basis': str(row[10] or '').strip(),
        'comment': str(row[11] or '').strip(),
        'hiddenInSource': str(row[7] or '').strip() == 'цена скрыта',
    })

benchmarks = []
ws2 = wb['Контрольные бюджеты']
for row in ws2.iter_rows(min_row=2, values_only=True):
    if row[0] is None:
        continue
    benchmarks.append({
        'name': str(row[0]),
        'area': float(row[1]),
        'min': float(row[2]),
        'base': float(row[4 - 1]),
        'max': float(row[4]),
        'note': str(row[7] or ''),
        'source': str(row[8] or ''),
    })

# Sources sheet
sources = []
ws3 = wb['Источники и допущения']
for row in ws3.iter_rows(min_row=2, values_only=True):
    if row[0] is None:
        continue
    sources.append({
        'url': str(row[0]),
        'used': str(row[1] or ''),
        'date': str(row[2] or ''),
        'comment': str(row[3] or ''),
    })

os.makedirs(os.path.dirname(OUT), exist_ok=True)
with open(OUT, 'w', encoding='utf-8') as f:
    json.dump({
        'title': 'Каркасный дом: справочник затрат',
        'sourceFile': SRC,
        'items': items,
        'benchmarks': benchmarks,
        'sources': sources,
    }, f, ensure_ascii=False, indent=1)

print(f'Wrote {OUT}: {len(items)} items, {len(benchmarks)} benchmarks, {len(sources)} sources')
