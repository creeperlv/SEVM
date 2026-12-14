# Assembly

The SEVM Assembly is a simplified Assembly language

Example of assembly file:
```
data:
str0 "Data"
data1 x"FF 90 EF 00"
data2 $"./file"
data2_len %data2
data1_len %data1
code:
.main:
set.uint8 $18 10
set.uint8 $19 11
math2 add uint8 $18 $19 $20
cvt uint8 float $20
math1 sin float $20 $21
.lbl_0: 
```
