// 项目关闭了隐式 using（避免 WinForms / WPF / OpenCvSharp 的三方类型撞名），
// 这里只放几乎每个文件都要用的基础命名空间。WPF / OpenCvSharp 按文件显式引入。

global using System;
global using System.Collections.Generic;
global using System.IO;
global using System.Linq;
global using System.Threading;
global using System.Threading.Tasks;
