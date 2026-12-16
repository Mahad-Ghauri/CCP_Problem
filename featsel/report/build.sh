#!/bin/bash
# build.sh: report.md -> report.docx (Times New Roman 12 pt, 2 cm margins, 10 pt tables) -> report.pdf
set -e
pandoc report.md -o raw.docx --reference-doc=reference.docx
python3 -I - <<'PY'
import zipfile,re
src=zipfile.ZipFile('raw.docx'); out=zipfile.ZipFile('report.docx','w',zipfile.ZIP_DEFLATED)
for it in src.infolist():
    d=src.read(it.filename)
    if it.filename=='word/document.xml':
        s=d.decode()
        s=re.sub(r'<w:pgMar [^>]*/>','',s)
        s=s.replace('</w:sectPr>','<w:pgSz w:w="11906" w:h="16838"/><w:pgMar w:top="1134" w:right="1134" w:bottom="1134" w:left="1134" w:header="708" w:footer="708" w:gutter="0"/></w:sectPr>')
        # 10 pt text inside tables
        s=re.sub(r'<w:tbl>.*?</w:tbl>',lambda m:re.sub(r'<w:r>(?!<w:rPr>)','<w:r><w:rPr><w:sz w:val="20"/></w:rPr>',m.group(0)).replace('<w:r><w:rPr>','<w:r><w:rPr><w:sz w:val="20"/>').replace('<w:sz w:val="20"/><w:sz w:val="20"/>','<w:sz w:val="20"/>'),s,flags=re.S)
        d=s.encode()
    if it.filename=='word/styles.xml':
        s=d.decode()
        # tighter paragraph spacing
        def st(sid,f):
            nonlocal_s=[s]
        def patch(s,sid,f):
            return re.sub(r'(<w:style [^>]*w:styleId="'+sid+r'".*?</w:style>)',lambda m:f(m.group(1)),s,count=1,flags=re.S)
        s=patch(s,'BodyText',lambda b:re.sub(r'<w:spacing [^>]*/>','<w:spacing w:before="0" w:after="100"/>',b))
        for sid,sz,bef in (('Heading1',28,220),('Heading2',24,140),('Heading3',24,100)):
            s=patch(s,sid,lambda b,sz=sz,bef=bef:re.sub(r'<w:color [^>]*/>','<w:color w:val="000000"/><w:b/>',
                re.sub(r'<w:sz w:val="\d+" ?/>',f'<w:sz w:val="{sz}"/>',re.sub(r'<w:spacing [^>]*/>',f'<w:spacing w:before="{bef}" w:after="60"/>',b))))
        s=s.replace('<w:color w:themeColor="accent1" w:themeShade="BF" />','<w:color w:val="000000"/>')
        d=s.encode()
    out.writestr(it,d)
out.close()
PY
rm raw.docx
soffice --headless --convert-to pdf report.docx >/dev/null 2>&1
python3 -I -c "import re;d=open('report.pdf','rb').read();print('pages',len(re.findall(rb'/Type\s*/Page[^s]',d)))"
