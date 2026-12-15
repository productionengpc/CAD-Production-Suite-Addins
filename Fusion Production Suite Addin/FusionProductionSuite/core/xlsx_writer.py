"""Zero-dependency native OpenXML (.xlsx) workbook writer in pure Python."""
from __future__ import annotations
import os
import re
import zipfile
from xml.sax.saxutils import escape
from typing import Any, List, Tuple


class SimpleXlsxSheet:
    def __init__(self, name: str):
        self.name = name
        self.headers: List[str] = []
        self.rows: List[Tuple[str, List[Any]]] = []  # (kind, values)

    def set_headers(self, *headers: str) -> None:
        self.headers = list(headers)

    def add_row(self, *values: Any) -> None:
        self.rows.append(("normal", list(values)))

    def add_total_row(self, *values: Any) -> None:
        self.rows.append(("total", list(values)))

    def add_styled_row(self, kind: str, *values: Any) -> None:
        self.rows.append((kind, list(values)))


class SimpleXlsxWorkbook:
    def __init__(self) -> None:
        self.sheets: List[SimpleXlsxSheet] = []

    def add_sheet(self, name: str) -> SimpleXlsxSheet:
        safe = re.sub(r'[\\/?*\[\]:]', "_", (name or "Sheet").strip()).strip("'") or "Sheet"
        safe = safe[:31]
        cand = safe
        idx = 1
        existing = {s.name.lower() for s in self.sheets}
        while cand.lower() in existing:
            idx += 1
            tag = f"_{idx}"
            cand = (safe[: 31 - len(tag)] + tag)
        sh = SimpleXlsxSheet(cand)
        self.sheets.append(sh)
        return sh

    @staticmethod
    def col_letter(zero_based: int) -> str:
        n = zero_based + 1
        out = ""
        while n > 0:
            rem = (n - 1) % 26
            out = chr(ord("A") + rem) + out
            n = (n - 1) // 26
        return out

    def save(self, filepath: str) -> None:
        if not self.sheets:
            self.add_sheet("Sheet1")
        parent = os.path.dirname(filepath)
        if parent:
            os.makedirs(parent, exist_ok=True)
        with zipfile.ZipFile(filepath, "w", zipfile.ZIP_DEFLATED) as zf:
            zf.writestr("[Content_Types].xml", self._content_types_xml())
            zf.writestr("_rels/.rels", self._root_rels_xml())
            zf.writestr("xl/workbook.xml", self._workbook_xml())
            zf.writestr("xl/_rels/workbook.xml.rels", self._workbook_rels_xml())
            zf.writestr("xl/styles.xml", self._styles_xml())
            for i, sh in enumerate(self.sheets, start=1):
                zf.writestr(f"xl/worksheets/sheet{i}.xml", self._sheet_xml(sh))

    def _content_types_xml(self) -> str:
        overrides = "".join(
            f'<Override PartName="/xl/worksheets/sheet{i}.xml" '
            'ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>'
            for i in range(1, len(self.sheets) + 1)
        )
        return (
            '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
            '<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">'
            '<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>'
            '<Default Extension="xml" ContentType="application/xml"/>'
            '<Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>'
            '<Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>'
            f"{overrides}</Types>"
        )

    @staticmethod
    def _root_rels_xml() -> str:
        return (
            '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
            '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">'
            '<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>'
            "</Relationships>"
        )

    def _workbook_xml(self) -> str:
        sheets_xml = "".join(
            f'<sheet name="{escape(sh.name)}" sheetId="{i}" r:id="rId{i}"/>'
            for i, sh in enumerate(self.sheets, start=1)
        )
        return (
            '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
            '<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" '
            'xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">'
            f"<sheets>{sheets_xml}</sheets></workbook>"
        )

    def _workbook_rels_xml(self) -> str:
        rels = "".join(
            f'<Relationship Id="rId{i}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet{i}.xml"/>'
            for i in range(1, len(self.sheets) + 1)
        )
        rels += (
            f'<Relationship Id="rId{len(self.sheets)+1}" '
            'Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>'
        )
        return (
            '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
            f'<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">{rels}</Relationships>'
        )

    @staticmethod
    def _styles_xml() -> str:
        return (
            '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
            '<styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">'
            '<numFmts count="1"><numFmt numFmtId="164" formatCode="#,##0.00"/></numFmts>'
            '<fonts count="6">'
            '<font><sz val="10"/><name val="Barlow"/></font>'
            '<font><b/><sz val="10"/><color rgb="FFFFFFFF"/><name val="Barlow"/></font>'
            '<font><b/><sz val="10"/><color rgb="FF102A43"/><name val="Barlow"/></font>'
            '<font><b/><sz val="10"/><color rgb="FF9B1C1C"/><name val="Barlow"/></font>'
            '<font><b/><sz val="10"/><color rgb="FF92400E"/><name val="Barlow"/></font>'
            '<font><b/><sz val="10"/><color rgb="FF166534"/><name val="Barlow"/></font>'
            '</fonts>'
            '<fills count="8">'
            '<fill><patternFill patternType="none"/></fill>'
            '<fill><patternFill patternType="gray125"/></fill>'
            '<fill><patternFill patternType="solid"><fgColor rgb="FF1B365D"/></patternFill></fill>'
            '<fill><patternFill patternType="solid"><fgColor rgb="FFF4F7FA"/></patternFill></fill>'
            '<fill><patternFill patternType="solid"><fgColor rgb="FFE2E8F0"/></patternFill></fill>'
            '<fill><patternFill patternType="solid"><fgColor rgb="FFFDE8E8"/></patternFill></fill>'
            '<fill><patternFill patternType="solid"><fgColor rgb="FFFEF3C7"/></patternFill></fill>'
            '<fill><patternFill patternType="solid"><fgColor rgb="FFDCFCE7"/></patternFill></fill>'
            '</fills>'
            '<borders count="2">'
            '<border><left/><right/><top/><bottom/><diagonal/></border>'
            '<border>'
            '<left style="thin"><color rgb="FFD9E2EC"/></left>'
            '<right style="thin"><color rgb="FFD9E2EC"/></right>'
            '<top style="thin"><color rgb="FFD9E2EC"/></top>'
            '<bottom style="thin"><color rgb="FFD9E2EC"/></bottom>'
            '<diagonal/></border>'
            '</borders>'
            '<cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>'
            '<cellXfs count="10">'
            '<xf numFmtId="0" fontId="0" fillId="0" borderId="1" xfId="0" applyBorder="1"/>'
            '<xf numFmtId="0" fontId="1" fillId="2" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center" wrapText="1"/></xf>'
            '<xf numFmtId="0" fontId="0" fillId="3" borderId="1" xfId="0" applyFill="1" applyBorder="1"/>'
            '<xf numFmtId="164" fontId="0" fillId="0" borderId="1" xfId="0" applyNumberFormat="1" applyBorder="1"/>'
            '<xf numFmtId="164" fontId="0" fillId="3" borderId="1" xfId="0" applyNumberFormat="1" applyFill="1" applyBorder="1"/>'
            '<xf numFmtId="0" fontId="2" fillId="4" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1"/>'
            '<xf numFmtId="164" fontId="2" fillId="4" borderId="1" xfId="0" applyNumberFormat="1" applyFont="1" applyFill="1" applyBorder="1"/>'
            '<xf numFmtId="0" fontId="3" fillId="5" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1"/>'
            '<xf numFmtId="0" fontId="4" fillId="6" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1"/>'
            '<xf numFmtId="0" fontId="5" fillId="7" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1"/>'
            '</cellXfs></styleSheet>'
        )

    def _sheet_xml(self, sh: SimpleXlsxSheet) -> str:
        max_cols = max([len(sh.headers)] + [len(v) for _, v in sh.rows] + [1])
        widths = [11.0] * max_cols
        for c, h in enumerate(sh.headers):
            widths[c] = max(widths[c], min(42.0, len(str(h)) + 4))
        for _, vals in sh.rows:
            for c, val in enumerate(vals[:max_cols]):
                s = f"{val:,.2f}" if isinstance(val, float) else ("" if val is None else str(val))
                widths[c] = max(widths[c], min(48.0, len(s) + 3))

        cols_xml = "".join(
            f'<col min="{c+1}" max="{c+1}" width="{w:.1f}" customWidth="1"/>'
            for c, w in enumerate(widths)
        )

        rows_xml: List[str] = []
        r_idx = 1
        if sh.headers:
            cells = "".join(self._cell_xml(c, r_idx, h, 1) for c, h in enumerate(sh.headers))
            rows_xml.append(f'<row r="{r_idx}" ht="24" customHeight="1">{cells}</row>')
            r_idx += 1

        for i, (kind, vals) in enumerate(sh.rows):
            zebra = (i % 2) == 1
            cells_list = []
            for c, val in enumerate(vals):
                is_float = isinstance(val, float)
                if kind == "total":
                    st = 6 if is_float else 5
                elif kind == "error":
                    st = 7
                elif kind == "warning":
                    st = 8
                elif kind == "success":
                    st = 9
                else:
                    st = (4 if zebra else 3) if is_float else (2 if zebra else 0)
                cells_list.append(self._cell_xml(c, r_idx, val, st))
            rows_xml.append(f'<row r="{r_idx}">{"".join(cells_list)}</row>')
            r_idx += 1

        pane = '<pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/>' if sh.headers else ""
        autofilter = (
            f'<autoFilter ref="A1:{self.col_letter(max_cols - 1)}{r_idx - 1}"/>'
            if sh.headers and r_idx > 2 else ""
        )
        return (
            '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
            '<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">'
            f'<sheetViews><sheetView workbookViewId="0">{pane}</sheetView></sheetViews>'
            f"<cols>{cols_xml}</cols><sheetData>{''.join(rows_xml)}</sheetData>{autofilter}</worksheet>"
        )

    def _cell_xml(self, col0: int, row1: int, val: Any, style_idx: int) -> str:
        ref = f"{self.col_letter(col0)}{row1}"
        if val is None:
            return f'<c r="{ref}" s="{style_idx}"/>'
        if isinstance(val, bool):
            val = "Yes" if val else "No"
        if isinstance(val, int):
            return f'<c r="{ref}" s="{style_idx}"><v>{val}</v></c>'
        if isinstance(val, float):
            if val != val or val in (float("inf"), float("-inf")):
                return f'<c r="{ref}" s="{style_idx}"/>'
            return f'<c r="{ref}" s="{style_idx}"><v>{val:.4f}</v></c>'
        txt = "".join(ch for ch in str(val) if ch in "\t\n\r" or ord(ch) >= 0x20)
        return f'<c r="{ref}" t="inlineStr" s="{style_idx}"><is><t>{escape(txt)}</t></is></c>'
