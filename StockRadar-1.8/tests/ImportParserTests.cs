using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace StockRadar
{
    internal static class ImportParserTests
    {
        static readonly Dictionary<string,string> roster = new Dictionary<string,string>{
            {"sh600000","浦发银行"},{"sz000001","平安银行"},{"sh600519","贵州茅台"},{"bj920001","纬达光电"},
            {"sh688981","中芯国际"},{"sz300750","宁德时代"},{"sz300059","东方财富"},{"sz000002","万科A"}
        };

        static void Check(bool ok,string why)
        {
            if(!ok) throw new InvalidOperationException("Import test failed: "+why);
        }
        static ImportResult Expect(string text,params string[] expected)
        {
            var result=ImportParser.Parse(text,roster);
            Check(result.Symbols.SequenceEqual(expected),text+" got "+string.Join(",",result.Symbols));
            return result;
        }
        static void Put(ZipArchive z,string path,string xml)
        {
            using(var w=new StreamWriter(z.CreateEntry(path).Open(),new UTF8Encoding(false)))w.Write(xml);
        }
        static void Excel(string file,bool unsafeXml)
        {
            const string ns="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            const string rel="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            using(var f=File.Create(file))
            using(var z=new ZipArchive(f,ZipArchiveMode.Create))
            {
                Put(z,"xl/workbook.xml","<workbook xmlns='"+ns+"' xmlns:r='"+rel+"'><sheets>"+
                    "<sheet name='主板' r:id='r1'/><sheet name='其他' r:id='r2'/>"+
                    "<sheet name='隐藏' state='hidden' r:id='r3'/></sheets></workbook>");
                Put(z,"xl/_rels/workbook.xml.rels","<Relationships xmlns='http://schemas.openxmlformats.org/package/2006/relationships'>"+
                    "<Relationship Id='r1' Type='"+rel+"/worksheet' Target='worksheets/sheet1.xml'/>"+
                    "<Relationship Id='r2' Type='"+rel+"/worksheet' Target='/xl/worksheets/sheet2.xml'/>"+
                    "<Relationship Id='r3' Type='"+rel+"/worksheet' Target='worksheets/sheet3.xml'/></Relationships>");
                Put(z,"xl/sharedStrings.xml","<sst xmlns='"+ns+"'><si><r><t>股票</t></r><r><t>代码</t></r></si><si><t>600000</t></si></sst>");
                Put(z,"xl/worksheets/sheet1.xml",(unsafeXml?"<!DOCTYPE worksheet [<!ENTITY bogus '600519'>]>":"")+
                    "<worksheet xmlns='"+ns+"'><sheetData>"+
                    "<row><c r='C1' t='s'><v>0</v></c></row>"+
                    "<row><c r='C2' t='n'><v>1</v></c><c r='D2'><v>600519</v></c></row>"+
                    "<row><c r='C3' t='s'><v>1</v></c></row>"+
                    "<row><c r='C4'><f>600519</f><v>600519</v></c></row>"+
                    "<row hidden='1'><c r='C5'><v>300750</v></c></row></sheetData></worksheet>");
                Put(z,"xl/worksheets/sheet2.xml","<worksheet xmlns='"+ns+"'><sheetData><row><c t='inlineStr'><is><t>纬达光电</t></is></c></row></sheetData></worksheet>");
                Put(z,"xl/worksheets/sheet3.xml","<worksheet xmlns='"+ns+"'><sheetData><row><c t='n'><v>300750</v></c></row></sheetData></worksheet>");
            }
        }
        static void Files()
        {
            var path=Path.Combine(Path.GetTempPath(),"StockRadar-parser-"+Guid.NewGuid().ToString("N"));
            string table=path+".csv", block=path+".blk",xlsx=path+".xlsx",other=path+".ebk";
            try
            {
                foreach(var enc in new Encoding[]{Encoding.UTF8,Encoding.GetEncoding(936),Encoding.GetEncoding(54936),
                    Encoding.Unicode,Encoding.BigEndianUnicode,new UnicodeEncoding(false,false)})
                {
                    File.WriteAllText(table,"序号,证券代码,证券简称,备注\r\n1,600000,浦发银行,\"一,二\"\r\n2,2,万科Ａ,600519\r\n",enc);
                    Check(ImportParser.ReadFile(table,roster).Symbols.SequenceEqual(new[]{"sh600000","sz000002"}),"CSV "+enc.WebName);
                }
                File.WriteAllText(block,"1600000\r\n0000001\r\n2920001\r\n1600000\r\n",Encoding.ASCII);
                var r=ImportParser.ReadFile(block,roster);
                Check(r.Symbols.Count==3 && r.Duplicates==1,"BLK");
                File.WriteAllText(other,"1.600519\r\n0.000001\r\n0.920001",Encoding.ASCII);
                Check(ImportParser.ReadFile(other,roster).Symbols.Count==3,"EBK");
                Excel(xlsx,false);
                Check(ImportParser.ReadFile(xlsx,roster).Symbols.SequenceEqual(new[]{"sz000001","sh600000","bj920001"}),"XLSX");
                Excel(xlsx,true);
                bool blocked=false;
                try { ImportParser.ReadFile(xlsx,roster); } catch(InvalidDataException){ blocked=true; }
                Check(blocked,"unsafe XML allowed");
            }
            finally
            {
                foreach(var file in new[]{table,block,xlsx,other}) if(File.Exists(file))File.Delete(file);
            }
        }
        public static void Run()
        {
            var batchIds=new[]{"sz000001","sh600519","bj920001","sh600519","sh000001"};
            var expected=new[]{"bj920001","sh600519","sz000001"};
            foreach(var format in new[]{0,1,2})
            {
                var ids=Radar.ExchangeList(batchIds,format);
                Check(ids.Length==3 && ids[2].Contains("000001"),"export leading zero and deduplication");
                Expect(string.Join("\r\n",ids),expected);
            }
            var batch=Expect("sh600000，000001.SZ；bj920001\r\n600000.SH、SZ 000001,600519","sh600000","sz000001","bj920001","sh600519");
            Check(batch.Duplicates==2 && batch.Rejected==0,"duplicate count");
            Expect("东方财富  600519 贵州茅台 日K线","sh600519");
            Expect("代码 600519\n证券代码：600519","sh600519");
            Expect("600519贵州茅台\n平安银行000001","sh600519","sz000001");
            Expect("600000，000001，贵州茅台，宁德时代","sh600000","sz000001","sh600519","sz300750");
            Expect("上证指数(000001)\nSH000001 平安银行\n平安银行\t600519\t12.23");
            Expect("代码,名称\n000001,上证指数\n000001,沪深300ETF\n000001,平安银行","sz000001");
            Expect("东方财富 600519","sh600519");
            Check(Expect("600519\t贵州茅台\t600519","sh600519").Duplicates==0,"volume mistaken for second code");
            Expect("1\t600519\t贵州茅台\t1200.77\t600000","sh600519");
            Expect("贵州茅台(600519) 123.45 +2.1%","sh600519");
            Expect("纬达光电\n万 科 Ａ\n平安银行", "bj920001","sz000002","sz000001");
            Expect("日期,成交量,最新价\r\n2026-12-18,600000,600519");
            Expect("序号\t股票代码\t名称\t现价\t成交量\n1\t1\t平安银行\t1.23\t600519\n2\t600000\t浦发银行\t2.1\t920001","sz000001","sh600000");
            Expect("代码,证券简称,交易所\r\n600000,平安银行,上海\r\n000001,平安银行,上交所\n600519,贵州茅台,沪A","sh600519");
            Expect("SZ600000 SH000001 1000001 HK600519 600000.SZ 920001.SH 1 00001 000001.SH");
            Expect("0.600000 600519.00 12.600000 20261221 12:00:01 600519元 13800000123 510300 399001");
            Expect("１.６０００００，ＳＺ０００００１，９２０００１．ＢＪ","sh600000","sz000001","bj920001");
            var unknown=Expect("123456\n399001\n不存在\n000001.SH");
            Check(unknown.Rejected==4 && unknown.Examples.Count>0,"unknowns");
            var list=new Dictionary<string,string>();
            var table=new StringBuilder("代码,名称,数量\r\n");
            for(int i=0;i<5582;i++)
            {
                var code=(600000+i).ToString(CultureInfo.InvariantCulture);
                list["sh"+code]="示例"+i;
                table.AppendLine(code+",示例"+i+",600519");
            }
            table.AppendLine("600000,示例0,600519");
            var timer=Stopwatch.StartNew();
            var large=ImportParser.Parse(table.ToString(),list);
            Check(large.Symbols.Count==5582 && large.Rejected==0 && large.Duplicates==1 &&
                large.Symbols[0]=="sh600000" && large.Symbols.Last()=="sh605581","large table");
            timer.Stop();
            Files();
            Console.WriteLine("Stock list parser passed: 5582 symbols ({0} ms), labels, markets, files, untrusted XML.",timer.ElapsedMilliseconds);
        }
    }
}
