/* Shared Copy, Excel, PDF, Print and CSV output. Every function takes rows of text; the first row is the header. */
(() => {
    "use strict";
    const encoder = new TextEncoder();
    const formula = value => (/^\s*[=+@-]/.test(value) ? "'" : "") + value;
    const fileName = extension => (location.pathname.split("/").filter(Boolean).pop() || "records") + "." + extension;
    function save(parts, type, extension) {
        const url = URL.createObjectURL(new Blob(parts, {type})), link = document.createElement("a");
        link.href = url; link.download = fileName(extension); link.click();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
    }
    async function copy(rows) {
        await navigator.clipboard.writeText(rows.map(row => row.map(formula).join("\t")).join("\n"));
    }
    function csv(rows) {
        const quote = value => '"' + formula(value).replaceAll('"', '""') + '"';
        save(["\uFEFF" + rows.map(row => row.map(quote).join(",")).join("\r\n")], "text/csv;charset=utf-8", "csv");
    }
    function parseCsv(text) {
        const rows = [[]];
        let field = "", quoted = false;
        text = text.replace(/^\uFEFF/, "");
        for (let i = 0; i < text.length; i++) {
            const char = text[i];
            if (quoted) {
                if (char !== '"') field += char;
                else if (text[i + 1] === '"') { field += '"'; i++; }
                else quoted = false;
            } else if (char === '"') quoted = true;
            else if (char === ",") { rows.at(-1).push(field); field = ""; }
            else if (char === "\n") { rows.at(-1).push(field); field = ""; rows.push([]); }
            else if (char !== "\r") field += char;
        }
        if (field || rows.at(-1).length) rows.at(-1).push(field); else rows.pop();
        return rows;
    }
    // An .xlsx file is a ZIP of XML parts. Entries are stored uncompressed, so no library is needed.
    const crcTable = Uint32Array.from({length:256}, (_, n) => { for (let k = 0; k < 8; k++) n = n & 1 ? 0xEDB88320 ^ n >>> 1 : n >>> 1; return n; });
    function crc32(bytes) {
        let crc = -1;
        for (const byte of bytes) crc = crcTable[(crc ^ byte) & 255] ^ crc >>> 8;
        return ~crc >>> 0;
    }
    function zip(files) {
        const parts = [], directory = [];
        let offset = 0, directorySize = 0;
        const record = (size, fields) => {
            const view = new DataView(new ArrayBuffer(size));
            for (const [at, bytes, value] of fields) bytes === 4 ? view.setUint32(at, value, true) : view.setUint16(at, value, true);
            return new Uint8Array(view.buffer);
        };
        for (const [path, contents] of files) {
            const name = encoder.encode(path), body = encoder.encode(contents), crc = crc32(body);
            parts.push(record(30, [[0,4,0x04034b50],[4,2,20],[6,2,0x800],[12,2,33],[14,4,crc],[18,4,body.length],[22,4,body.length],[26,2,name.length]]), name, body);
            directory.push(record(46, [[0,4,0x02014b50],[4,2,20],[6,2,20],[8,2,0x800],[14,2,33],[16,4,crc],[20,4,body.length],[24,4,body.length],[28,2,name.length],[42,4,offset]]), name);
            offset += 30 + name.length + body.length;
            directorySize += 46 + name.length;
        }
        return [...parts, ...directory, record(22, [[0,4,0x06054b50],[8,2,files.length],[10,2,files.length],[12,4,directorySize],[16,4,offset]])];
    }
    function excel(rows) {
        const escape = value => value.replace(/[\u0000-\u0008\u000B\u000C\u000E-\u001F]/g, "").replace(/[&<>]/g, c => ({"&":"&amp;","<":"&lt;",">":"&gt;"})[c]);
        const head = '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>';
        const main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main", office = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        const packages = "http://schemas.openxmlformats.org/package/2006/", types = "application/vnd.openxmlformats-officedocument.spreadsheetml.";
        const relation = (type, target) => `${head}<Relationships xmlns="${packages}relationships"><Relationship Id="rId1" Type="${office}/${type}" Target="${target}"/></Relationships>`;
        const cells = rows.map(row => "<row>" + row.map(value => `<c t="inlineStr"><is><t xml:space="preserve">${escape(value)}</t></is></c>`).join("") + "</row>").join("");
        save(zip([
            ["[Content_Types].xml", `${head}<Types xmlns="${packages}content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="${types}sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="${types}worksheet+xml"/></Types>`],
            ["_rels/.rels", relation("officeDocument", "xl/workbook.xml")],
            ["xl/workbook.xml", `${head}<workbook xmlns="${main}" xmlns:r="${office}"><sheets><sheet name="Records" sheetId="1" r:id="rId1"/></sheets></workbook>`],
            ["xl/_rels/workbook.xml.rels", relation("worksheet", "worksheets/sheet1.xml")],
            ["xl/worksheets/sheet1.xml", `${head}<worksheet xmlns="${main}"><sheetData>${cells}</sheetData></worksheet>`]
        ]), types + "sheet", "xlsx");
    }
    // Pages are drawn on a canvas so names in any script use the browser's fonts. The text is therefore not selectable.
    async function pdf(rows, title) {
        const width = 842, height = 595, scale = 2, margin = 30, pad = 5, line = 12;
        const canvas = document.createElement("canvas"), draw = canvas.getContext("2d");
        canvas.width = width * scale; canvas.height = height * scale;
        const font = bold => { draw.font = (bold ? "600 " : "") + '9px "Segoe UI",Arial,sans-serif'; };
        font(true);
        const wanted = rows[0].map((_, i) => Math.min(220, Math.max(40, ...rows.map(row => draw.measureText(row[i] ?? "").width + pad * 2 + 2))));
        const factor = (width - margin * 2) / wanted.reduce((a, b) => a + b, 0), widths = wanted.map(w => w * factor);
        const wrap = (text, limit) => {
            const lines = [""];
            for (const word of text.split(/(?<=\s)/)) {
                if (draw.measureText(lines.at(-1) + word.trimEnd()).width <= limit) { lines[lines.length - 1] += word; continue; }
                if (lines.at(-1)) lines.push("");
                for (const char of word) {
                    if (lines.at(-1) && draw.measureText(lines.at(-1) + char).width > limit) lines.push("");
                    lines[lines.length - 1] += char;
                }
            }
            return lines.slice(0, 30);
        };
        const pages = [];
        let y;
        function row(values, header) {
            font(header);
            const cells = widths.map((w, i) => wrap(values[i] ?? "", w - pad * 2)), tall = Math.max(...cells.map(c => c.length)) * line + pad * 2;
            if (!header && y + tall > height - margin) return false;
            let x = margin;
            cells.forEach((lines, i) => {
                if (header) { draw.fillStyle = "#eef1fb"; draw.fillRect(x, y, widths[i], tall); }
                draw.strokeStyle = "#cfd5e4"; draw.lineWidth = .5; draw.strokeRect(x, y, widths[i], tall);
                draw.fillStyle = "#20212b"; lines.forEach((text, n) => draw.fillText(text, x + pad, y + pad + 8 + n * line));
                x += widths[i];
            });
            y += tall;
            return true;
        }
        function begin() {
            draw.setTransform(scale, 0, 0, scale, 0, 0);
            draw.fillStyle = "white"; draw.fillRect(0, 0, width, height);
            draw.fillStyle = "#28369d"; draw.font = '600 14px "Segoe UI",Arial,sans-serif'; draw.fillText(title, margin, margin + 8);
            y = margin + 20;
            row(rows[0], true);
        }
        async function end() {
            const blob = await new Promise(resolve => canvas.toBlob(resolve, "image/jpeg", .9));
            pages.push(new Uint8Array(await blob.arrayBuffer()));
        }
        begin();
        for (const values of rows.slice(1)) if (!row(values)) { await end(); begin(); row(values); }
        await end();
        const parts = [], offsets = [];
        let length = 0;
        const write = part => { const bytes = typeof part === "string" ? encoder.encode(part) : part; parts.push(bytes); length += bytes.length; };
        const object = (id, ...body) => { offsets[id] = length; write(id + " 0 obj\n"); body.forEach(write); write("\nendobj\n"); };
        write("%PDF-1.4\n");
        object(1, "<</Type/Catalog/Pages 2 0 R>>");
        object(2, `<</Type/Pages/Count ${pages.length}/Kids[${pages.map((_, i) => 3 + i * 3 + " 0 R").join(" ")}]>>`);
        pages.forEach((image, i) => {
            const id = 3 + i * 3, content = `q ${width} 0 0 ${height} 0 0 cm /I Do Q`;
            object(id, `<</Type/Page/Parent 2 0 R/MediaBox[0 0 ${width} ${height}]/Resources<</XObject<</I ${id + 2} 0 R>>>>/Contents ${id + 1} 0 R>>`);
            object(id + 1, `<</Length ${content.length}>>stream\n${content}\nendstream`);
            object(id + 2, `<</Type/XObject/Subtype/Image/Width ${canvas.width}/Height ${canvas.height}/ColorSpace/DeviceRGB/BitsPerComponent 8/Filter/DCTDecode/Length ${image.length}>>stream\n`, image, "\nendstream");
        });
        const start = length;
        write(`xref\n0 ${offsets.length}\n0000000000 65535 f \n` + offsets.slice(1).map(o => String(o).padStart(10, "0") + " 00000 n \n").join("") +
            `trailer<</Size ${offsets.length}/Root 1 0 R>>\nstartxref\n${start}\n%%EOF`);
        save(parts, "application/pdf", "pdf");
    }
    function print(rows, title) {
        const frame = document.createElement("iframe");
        frame.hidden = true;
        document.body.append(frame);
        const doc = frame.contentDocument, heading = doc.createElement("h1"), table = doc.createElement("table");
        doc.title = heading.textContent = title;
        heading.style.cssText = "font:600 16px Arial";
        table.style.cssText = "border-collapse:collapse;font:12px Arial;width:100%";
        rows.forEach((values, index) => {
            const row = table.insertRow();
            for (const value of values) {
                const cell = doc.createElement(index ? "td" : "th");
                cell.textContent = value;
                cell.style.cssText = "border:1px solid #ccc;padding:7px;text-align:left";
                row.append(cell);
            }
        });
        doc.body.append(heading, table);
        frame.contentWindow.onafterprint = () => frame.remove();
        frame.contentWindow.focus();
        frame.contentWindow.print();
    }
    window.HrExport = {copy, csv, excel, pdf, print, parseCsv};
})();
