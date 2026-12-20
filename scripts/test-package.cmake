# Installs build/packages/Sevm.<version>.nupkg into a fresh project outside of the repository and
# runs the embedding sample with it, first with dotnet run, then published for this platform.
# Needs the CMake build, for plugin.sevm.
#   cmake -DPLUGIN=build/msvc-x64/tests/samples/plugin.sevm -P scripts/test-package.cmake
#   wsl -- cmake -DPLUGIN=build/msvc-x64/tests/samples/plugin.sevm -P scripts/test-package.cmake
cmake_minimum_required(VERSION 3.24)
get_filename_component(root ${CMAKE_CURRENT_LIST_DIR}/.. ABSOLUTE)
get_filename_component(plugin ${PLUGIN} ABSOLUTE)
file(GLOB packages ${root}/build/packages/Sevm.[0-9]*.nupkg)
list(LENGTH packages count)
if(NOT count EQUAL 1 OR NOT EXISTS ${plugin})
  message(FATAL_ERROR "needs one package in build/packages (found ${count}) and PLUGIN")
endif()
string(REGEX REPLACE ".*/Sevm\\.(.*)\\.nupkg" "\\1" version "${packages}")
if(CMAKE_HOST_WIN32)
  set(temp $ENV{TEMP})
  set(home $ENV{USERPROFILE})
  set(rid win-x64)
  set(exe .exe)
else()
  set(temp /tmp)
  set(home $ENV{HOME})
  set(rid linux-x64)
endif()
file(TO_CMAKE_PATH "${temp}" temp)
file(TO_CMAKE_PATH "${home}" home)
string(RANDOM LENGTH 8 id)
set(dir ${temp}/sevm-package-${id})
file(COPY ${root}/samples/embedding/csharp/Program.cs DESTINATION ${dir})
# Its own package directory, because the normal one would keep an older package of the same
# version. Packages that are there already, such as those of the SDK, can be used.
file(WRITE ${dir}/fresh.csproj "<Project Sdk=\"Microsoft.NET.Sdk\">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <RestorePackagesPath>${dir}/packages</RestorePackagesPath>
    <RestoreFallbackFolders>${home}/.nuget/packages</RestoreFallbackFolders>
    <RestoreAdditionalProjectSources>${root}/build/packages</RestoreAdditionalProjectSources>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include=\"Sevm\" Version=\"${version}\" />
  </ItemGroup>
</Project>
")
function(check)
  execute_process(COMMAND ${CMAKE_COMMAND} "-DCOMMAND=${ARGN};${plugin}" -DEXPECTED=${root}/samples/embedding/expected.txt
    -P ${root}/tests/samples/compare.cmake COMMAND_ERROR_IS_FATAL ANY)
endfunction()
execute_process(COMMAND dotnet build ${dir} -c Release --nologo -v quiet COMMAND_ERROR_IS_FATAL ANY)
check(dotnet ${dir}/bin/Release/net10.0/fresh.dll)
execute_process(COMMAND dotnet publish ${dir} -c Release -r ${rid} --self-contained false -o ${dir}/published --nologo -v quiet
  COMMAND_ERROR_IS_FATAL ANY)
check(${dir}/published/fresh${exe})
file(REMOVE_RECURSE ${dir})
message(STATUS "Sevm ${version} works on ${rid}")
