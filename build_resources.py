#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
构建前运行：从 cmdlib.json 与词典源生成程序所需的压缩嵌入资源。

  python build_resources.py

生成：
  cmdlib.template.dat  —— gzip 压缩的 TAB 分隔命令模板（8 字段）
  cisco_dict.dat       —— gzip 压缩的离线翻译词典

这两个二进制文件不提交到仓库，clone 后运行本脚本即可生成。
"""
import gzip
import json
import os

BASE = os.path.dirname(os.path.abspath(__file__))
FIELDS = ['Vendor', 'DeviceType', 'Tag', 'Command', 'Purpose', 'Notes', 'Options', 'Example']


def clean(v):
    return ' '.join(str(v or '').replace('\t', ' ').replace('\r', ' ').replace('\n', ' ').split())


def build_template():
    path = os.path.join(BASE, 'cmdlib.json')
    if not os.path.exists(path):
        print('跳过 cmdlib.template.dat：未找到 cmdlib.json')
        return
    data = json.load(open(path, encoding='utf-8'))
    lines = []
    for c in data['Commands']:
        lines.append('\t'.join(clean(c.get(k, '')) for k in FIELDS))
    raw = '\n'.join(lines).encode('utf-8')
    out = os.path.join(BASE, 'cmdlib.template.dat')
    with gzip.GzipFile(out, 'wb', compresslevel=9, mtime=0) as g:
        g.write(raw)
    print('cmdlib.template.dat: %d 条, %.2f MB' % (len(lines), os.path.getsize(out) / 1048576))


def build_dict():
    src = os.path.join(BASE, 'cisco_dict.tsv')
    if not os.path.exists(src):
        print('跳过 cisco_dict.dat：未找到 cisco_dict.tsv')
        return
    raw = open(src, 'rb').read()
    out = os.path.join(BASE, 'cisco_dict.dat')
    with gzip.GzipFile(out, 'wb', compresslevel=9, mtime=0) as g:
        g.write(raw)
    print('cisco_dict.dat: %.1f KB' % (os.path.getsize(out) / 1024))


if __name__ == '__main__':
    build_template()
    build_dict()
    print('完成。现在可以运行 dotnet build NetCmdQuery.csproj -c Release')
