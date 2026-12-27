# cmake -DDOTNET= -DROOT= -DURT= -DSEVMASM= -DDIR= -P msbuild.cmake
# Builds projects that import Sevm.Program.props as a user does, with dotnet build only.
cmake_policy(VERSION 3.24)
file(REMOVE_RECURSE ${DIR})
set(import "<Import Project=\"${ROOT}/src/tools/sevmciltcore/Sevm.Program.props\" />")

function(check condition text)
  cmake_language(EVAL CODE "if(NOT (${condition}))\n message(FATAL_ERROR [==[${text}\n${log}]==])\n endif()")
endfunction()
function(build project)
  execute_process(COMMAND ${DOTNET} build ${DIR}/${project} -c Release --nologo ${ARGN}
    OUTPUT_VARIABLE out ERROR_VARIABLE out RESULT_VARIABLE result)
  set(log "${out}" PARENT_SCOPE)
  set(result "${result}" PARENT_SCOPE)
endfunction()

# A module for a host: a library, with all options. The program uses it.
file(WRITE ${DIR}/lib/lib.csproj "<Project Sdk=\"Microsoft.NET.Sdk\">
  ${import}
  <PropertyGroup>
    <SevmModule>true</SevmModule>
    <SevmModuleName>answers</SevmModuleName>
    <Version>2.3.4</Version>
    <SevmAuthor>A. U. Thor</SevmAuthor>
    <SevmLicense>MIT</SevmLicense>
    <SevmUrl>https://example.com/</SevmUrl>
    <SevmStripLocals>true</SevmStripLocals>
    <SevmDumpAsm>true</SevmDumpAsm>
    <SevmOutput>../app/out dir/answers.sevm</SevmOutput>
  </PropertyGroup>
  <ItemGroup><ProjectReference Include=\"${ROOT}/src/tools/sevmciltcore/sevmciltcore.csproj\" /></ItemGroup>
</Project>")
file(WRITE ${DIR}/lib/Lib.cs "using sevmciltcore;
public static class Lib
{
    [SevmExport(\"answer\")] public static int Answer() => Hidden(40);
    private static int Hidden(int x) => x + 2;
}")
build(lib)
check("result EQUAL 0" "the library does not build")
set(module "${DIR}/app/out dir/answers.sevm")
check("EXISTS [[${module}]]" "SevmOutput was not used")
check("EXISTS [[${DIR}/app/out dir/answers.sevmasm]]" "SevmDumpAsm was not used")
execute_process(COMMAND ${DOTNET} ${SEVMASM} inspect ${module} OUTPUT_VARIABLE log ERROR_VARIABLE log)
foreach(text answers 2.3.4 "A. U. Thor" MIT https://example.com/)
  string(FIND "${log}" "${text}" at)
  check("at GREATER -1" "'${text}' is missing in the module")
endforeach()

# A program. The translator and the libraries must not go into its output directory.
file(WRITE ${DIR}/app/app.csproj "<Project Sdk=\"Microsoft.NET.Sdk\">
  ${import}
  <PropertyGroup><OutputType>Exe</OutputType></PropertyGroup>
  <ItemGroup><ProjectReference Include=\"${ROOT}/src/tools/Sevm.Net.Standard/Sevm.Net.Standard.csproj\" /></ItemGroup>
</Project>")
file(WRITE ${DIR}/app/App.cs "using System;
using sevmciltcore;
public static class App
{
    [SevmImport(\"answers\", \"answer\")] private static extern int Answer();
    public static void Main() => Console.WriteLine(\"answer \" + Answer().ToString());
}")
build(app -o "${DIR}/app/out dir")
check("result EQUAL 0" "the program does not build")
check("NOT EXISTS [[${DIR}/app/out dir/sevmciltc.dll]]" "the translator is in the directory of the program")
check("NOT EXISTS [[${DIR}/app/out dir/Sevm.Net.Standard.sevm]]" "a library was translated")
set(program "${DIR}/app/out dir/app.sevm")
execute_process(COMMAND ${URT} ${program} OUTPUT_VARIABLE log ERROR_VARIABLE log)
check("log STREQUAL \"answer 42\\n\"" "wrong output")

# Nothing changed, an option changed, the source changed.
file(SHA256 ${program} first)
build(app -o "${DIR}/app/out dir")
check("result EQUAL 0 AND NOT log MATCHES \"app[.]sevm\"" "it was translated again without a change")
build(app -o "${DIR}/app/out dir" -p:SevmAuthor=Me)
file(SHA256 ${program} second)
check("result EQUAL 0 AND NOT first STREQUAL second" "a new option was ignored")
file(READ ${DIR}/app/App.cs source)
string(REPLACE "answer " "result " source "${source}")
file(WRITE ${DIR}/app/App.cs "${source}")
build(app -o "${DIR}/app/out dir")
execute_process(COMMAND ${URT} ${program} OUTPUT_VARIABLE log ERROR_VARIABLE log)
check("log STREQUAL \"result 42\\n\"" "a change of the source was ignored")

# With the garbage collector.
build(app -o "${DIR}/app/collected dir" -p:SevmGarbageCollector=true -p:SevmDumpAsm=true)
check("result EQUAL 0" "the program does not build with the collector")
execute_process(COMMAND ${URT} --lib-path "${DIR}/app/out dir" "${DIR}/app/collected dir/app.sevm" OUTPUT_VARIABLE log ERROR_VARIABLE log)
if(GC)
  check("log STREQUAL \"result 42\\n\"" "wrong output with the collector")
else()
  check("log MATCHES \"NotSupportedException\"" "the program runs without the collector")
endif()
file(READ "${DIR}/app/collected dir/app.sevmasm" log)
check("log MATCHES \"syscall [0-9]+ .[0-9]+ 0x00F0\"" "SevmGarbageCollector was not used")
build(app -o "${DIR}/app/collected dir" -p:SevmGarbageCollector=other)
check("NOT result EQUAL 0 AND log MATCHES \"must be true or false\"" "a wrong value of SevmGarbageCollector was accepted")
build(app -o "${DIR}/app/collected dir" -p:SevmLockWithoutThreads=other)
check("NOT result EQUAL 0 AND log MATCHES \"must be fail or ignore\"" "a wrong value of SevmLockWithoutThreads was accepted")
build(app -o "${DIR}/app/collected dir" -p:SevmLockWithoutThreads=ignore)
check("result EQUAL 0" "the program does not build with SevmLockWithoutThreads")
build(app -o "${DIR}/app/out dir")

# Source lines: the module is the same wherever the sources are, also on a build server.
foreach(place one/app "two dir/deeper/app")
  file(COPY ${DIR}/app/app.csproj DESTINATION "${DIR}/${place}")
  file(WRITE "${DIR}/${place}/Game/Items.cs" "public static class Items
{
    public static int Give(int id)
    {
        try
        {
            return Find(id);
        }
        finally
        {
            System.Console.WriteLine(\"left\");
        }
    }

    private static int Find(int id) =>
        id > 5
            ? throw new System.ArgumentException(\"no item\")
            : id;
}")
  file(WRITE "${DIR}/${place}/App.cs" "using System;
public static class App
{
    public static void Main()
    {
        try { Items.Give(7); }
        catch (ArgumentException e) { Console.WriteLine(e.StackTrace); }
        Items.Give(8);
    }
}")
endforeach()
build(one/app -p:SevmSourceLines=true)
check("result EQUAL 0" "the program does not build with SevmSourceLines")
build("two dir/deeper/app" -p:SevmSourceLines=true -p:ContinuousIntegrationBuild=true)
check("result EQUAL 0" "the program does not build with SevmSourceLines and ContinuousIntegrationBuild")
set(first "${DIR}/one/app/bin/Release/netstandard2.0/app.sevm")
execute_process(COMMAND ${CMAKE_COMMAND} -E compare_files ${first} "${DIR}/two dir/deeper/app/bin/Release/netstandard2.0/app.sevm" RESULT_VARIABLE result)
check("result EQUAL 0" "the module depends on where the sources are")
execute_process(COMMAND ${URT} ${first} OUTPUT_VARIABLE log ERROR_VARIABLE log)
foreach(text "Items::Find[(]int32[)][+]0x[0-9A-F]+ in Game/Items.cs:1[67]\n" "Items::Give[(]int32[)][+]0x[0-9A-F]+ in Game/Items.cs:7\n"
    "App::Main[(][)][+]0x[0-9A-F]+ in App.cs:6\n" "Unhandled exception. System.ArgumentException: no item\n" "App::Main[(][)][+]0x[0-9A-F]+ in App.cs:8\n")
  check("log MATCHES [==[${text}]==]" "'${text}' is missing in the trace")
endforeach()
build(one/app -p:SevmSourceLines=other)
check("NOT result EQUAL 0 AND log MATCHES \"must be true or false\"" "a wrong value of SevmSourceLines was accepted")

# Clean removes the module.
execute_process(COMMAND ${DOTNET} clean ${DIR}/app -c Release -o "${DIR}/app/out dir" OUTPUT_VARIABLE log ERROR_VARIABLE log)
check("NOT EXISTS [[${program}]]" "clean left the module")

# Errors have the position in the source, and fail the build.
file(WRITE ${DIR}/app/App.cs "public static class App\n{\n    public static void Main() { System.Console.WriteLine(new int[2, 2].Length); }\n}\n")
build(app)
check("NOT result EQUAL 0 AND log MATCHES \"App[.]cs[(]3[)]: error SCIL013\"" "the error is not reported")
build(app -p:SevmModule=false)
check("result EQUAL 0" "SevmModule=false still translates")
