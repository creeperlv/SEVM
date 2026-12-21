# cmake -DDOTNET= -DROOT= -DURT= -DDIR= [-DSOURCE=<feed> -DVERSION=] -P sdk.cmake
# Makes the package Sevm.Sdk and uses it in fresh projects. With SOURCE, tests the package of that feed instead.
cmake_policy(VERSION 3.24)
file(REMOVE_RECURSE ${DIR})
if(NOT SOURCE)
  set(SOURCE ${DIR}/feed)
  execute_process(COMMAND ${DOTNET} pack ${ROOT}/src/tools/Sevm.Sdk -o ${SOURCE} --nologo -v quiet COMMAND_ERROR_IS_FATAL ANY)
  file(GLOB package ${SOURCE}/Sevm.Sdk.*.nupkg)
  string(REGEX REPLACE ".*/Sevm\\.Sdk\\.(.*)\\.nupkg" "\\1" VERSION "${package}")
endif()

# Only this feed and an empty package directory, so nothing else can help.
set(ENV{NUGET_PACKAGES} ${DIR}/packages)
file(WRITE ${DIR}/work/nuget.config "<configuration><packageSources><clear /><add key=\"sevm\" value=\"${SOURCE}\" /></packageSources></configuration>")
# Stop MSBuild from finding those of the repository, if DIR is inside of it.
file(WRITE ${DIR}/work/Directory.Build.props "<Project />")
file(WRITE ${DIR}/work/Directory.Build.targets "<Project />")

function(project name properties items code)
  file(WRITE ${DIR}/work/${name}/${name}.csproj "<Project Sdk=\"Sevm.Sdk/${VERSION}\">
  <PropertyGroup>${properties}</PropertyGroup>
  <ItemGroup>${items}</ItemGroup>
</Project>")
  file(WRITE ${DIR}/work/${name}/${name}.cs "${code}")
endfunction()
function(build name wanted)
  # A reused MSBuild process may still have the files of the package from the last run.
  execute_process(COMMAND ${DOTNET} build ${DIR}/work/${name} -c Release --nologo -nodeReuse:false OUTPUT_VARIABLE out ERROR_VARIABLE out RESULT_VARIABLE result)
  if((wanted AND NOT out MATCHES "${wanted}") OR (NOT wanted AND NOT result EQUAL 0))
    message(FATAL_ERROR "${name}: ${result}, expected '${wanted}'\n${out}")
  endif()
endfunction()

project(library "" "" "using sevmciltcore;
public static class Library
{
    [SevmImport(\"module\", \"twice\")] public static extern int Twice(int x);
}")
project(module "<SevmModule>true</SevmModule><SevmOutput>../app/bin/Release/netstandard2.0/module.sevm</SevmOutput>" ""
"using sevmciltcore;
public static class Module
{
    [SevmExport(\"twice\")] public static int Twice(int x) => x * 2;
}")
project(app "<OutputType>Exe</OutputType><UseSevmNetStandard>true</UseSevmNetStandard>" "<ProjectReference Include=\"../library/library.csproj\" />"
"using System;
public static class App
{
    public static void Main(string[] args) => Console.WriteLine(args[0] + Library.Twice(21).ToString());
}")
build(module "")
build(app "")
execute_process(COMMAND ${URT} ${DIR}/work/app/bin/Release/netstandard2.0/app.sevm "answer " OUTPUT_VARIABLE out ERROR_VARIABLE out)
if(NOT out STREQUAL "answer 42\n")
  message(FATAL_ERROR "wrong output: ${out}")
endif()

# With the garbage collector.
project(collected "<OutputType>Exe</OutputType><UseSevmNetStandard>true</UseSevmNetStandard><SevmGarbageCollector>true</SevmGarbageCollector>" ""
"using System;
public static class P
{
    public static void Main()
    {
        for (int i = 0; i < 100000; i++)
            i.ToString();
        Console.WriteLine(GC.CollectionCount(0) > 0 ? \"collected\" : \"not collected\");
    }
}")
build(collected "")
execute_process(COMMAND ${URT} ${DIR}/work/collected/bin/Release/netstandard2.0/collected.sevm OUTPUT_VARIABLE out ERROR_VARIABLE out)
if(GC AND NOT out STREQUAL "collected\n" OR NOT GC AND NOT out MATCHES "NotSupportedException")
  message(FATAL_ERROR "wrong output: ${out}")
endif()

# JavaScript, in a project without C#.
if(GC)
  file(WRITE ${DIR}/work/script/script.csproj "<Project Sdk=\"Sevm.Sdk/${VERSION}\">
  <ItemGroup><SevmJavaScript Include=\"main.js\" Urt=\"true\" /></ItemGroup>
</Project>")
  file(WRITE ${DIR}/work/script/main.js "import { text } from './other.js'; console.log(text, [1, 2]);")
  file(WRITE ${DIR}/work/script/other.js "export const text = 'from JavaScript';")
  build(script "")
  execute_process(COMMAND ${URT} ${DIR}/work/script/bin/Release/netstandard2.0/main.sevm OUTPUT_VARIABLE out ERROR_VARIABLE out)
  if(NOT out STREQUAL "from JavaScript [ 1, 2 ]\n")
    message(FATAL_ERROR "wrong output: ${out}")
  endif()
endif()

# A project can keep its own SDK and take only the settings from the package.
file(WRITE ${DIR}/work/settings/settings.csproj "<Project Sdk=\"Microsoft.NET.Sdk\">
  <Import Project=\"Sevm.Program.props\" Sdk=\"Sevm.Sdk\" Version=\"${VERSION}\" />
  <PropertyGroup><OutputType>Exe</OutputType><UseSevmNetStandard>true</UseSevmNetStandard></PropertyGroup>
</Project>")
file(WRITE ${DIR}/work/settings/settings.cs "public static class P { public static void Main() => System.Console.WriteLine(\"settings\"); }")
build(settings "")
execute_process(COMMAND ${URT} ${DIR}/work/settings/bin/Release/netstandard2.0/settings.sevm OUTPUT_VARIABLE out ERROR_VARIABLE out)
if(NOT out STREQUAL "settings\n")
  message(FATAL_ERROR "wrong output: ${out}")
endif()

# Without UseSevmNetStandard, there is no Console.
project(embedded "<OutputType>Exe</OutputType>" "" "public static class P { public static void Main() => System.Console.WriteLine(1); }")
build(embedded "error CS0234")
project(rejected "<OutputType>Exe</OutputType>" "" "public static class P { public static string Main2(object o) => o.ToString(); public static void Main() { Main2(5); } }")
build(rejected "rejected[.]cs[(]1[)]: error SCIL006")
message(STATUS "Sevm.Sdk ${VERSION} works")
