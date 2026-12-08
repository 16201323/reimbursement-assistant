"""Synthetic monetary-boundary PDFs; never changes the private source invoice."""
from pathlib import Path
from decimal import Decimal
import sys
import pymupdf

out=Path(sys.argv[1]);out.mkdir(parents=True,exist_ok=True)
for name in ['million','long-body','long-tax','commas','small','bad-gross','bad-item','bad-tax','extra-total','bad-precision','missing-total','overlap-unit-price']:
    net=Decimal('1150485.44');tax=Decimal('34514.56')
    if name=='long-body':net=Decimal('1234567890123.45');tax=Decimal('0')
    if name=='long-tax':net=Decimal('1234567890123.45');tax=Decimal('1000000000000')
    if name=='small':net=Decimal('100');tax=Decimal('3')
    gross=net+tax
    with pymupdf.open() as doc:
        p=doc.new_page(width=842,height=595)
        def put(text,x,y):p.insert_text((x,595-y),text,fontname='china-s',fontsize=10)
        def money(value,right,y,currency=False,precision=False):
            text=(f'{value:,.2f}' if name=='commas' else f'{value:.2f}')+('0' if precision else '')
            if currency:text='¥'+text
            p.insert_text((right-pymupdf.get_text_length(text,fontname='helv',fontsize=10),595-y),text,fontname='helv',fontsize=10)
        put('电子发票（增值税专用发票）',250,560);put('发票号码：26300000000000000101',550,540);put('开票日期：2026年12月07日',550,520)
        put('购买方信息',20,480);put('销售方信息',440,480);put('名称：合肥诚纬科技有限公司',40,460);put('名称：测试销售公司',460,460)
        put('统一社会信用代码/纳税人识别号：91340102MAKN8GLW7H',40,435);put('统一社会信用代码/纳税人识别号：91360108MA35KGBT7H',440,415)
        for text,x in [('项目名称',40),('单价',490),('金额',590),('税率/征收率',670),('税额',770)]:put(text,x,390)
        put('*研发和技术服务*技术开发',40,365);put('0.00000000001',440 if name=='overlap-unit-price' else 350,365);put('3%',680,365)
        money(net+(1 if name=='bad-item' else 0),620,365);money(tax+(1 if name=='bad-tax' else 0),820,365)
        if name!='missing-total':
            put('合计',40,290);money(net,620,290,True,name=='bad-precision');money(tax,820,290,True)
        if name=='extra-total':put('合计',40,270);money(net,620,270,True);money(tax,820,270,True)
        put('价税合计（大写）测试金额',40,180);put('（小写）',520,180);money(gross+(1 if name=='bad-gross' else 0),740,180,True)
        put('仅供软件回归测试',40,80);doc.save(out/(name+'.pdf'))
