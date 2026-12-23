# Installs the packages Sevm and Sevm.Bcl of build/packages into a fresh project outside of the repository and
# runs the embedding sample with them, first with dotnet run, then published for this platform. Then the same
# with the files sample, which has only Sevm.Bcl in its project.
# Needs the CMake build, for the programs.
#   cmake -DPLUGIN=build/msvc-x64/tests/samples/plugin.sevm -P scripts/test-package.cmake
#   wsl -- cmake -DPLUGIN=build/msvc-x64/tests/samples/plugin.sevm -P scripts/test-package.cmake
cmake_minimum_required(VERSION 3.24)
get_filename_component(root ${CMAKE_CURRENT_LIST_DIR}/.. ABSOLUTE)
get_filename_component(plugin ${PLUGIN} ABSOLUTE)
file(GLOB packages ${root}/build/packages/Sevm.[0-9]*.nupkg)
list(LENGTH packages count)
get_filename_component(visits ${plugin} DIRECTORY)
set(visits ${visits}/files_visits.sevm)
if(NOT count EQUAL 1 OR NOT EXISTS ${plugin} OR NOT EXISTS ${visits})
  message(FATAL_ERROR "needs one package in build/packages (found ${count}) and PLUGIN next to files_visits.sevm")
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
set(temp ${temp}/sevm-package-${id})

# Builds a project in both ways and runs check(<command>) for each.
function(fresh_project name package)
  set(dir ${temp}/${name})
  file(COPY ${ARGN} DESTINATION ${dir})
  # Its own package directory, because the normal one would keep an older package of the same
  # version. Packages that are there already, such as those of the SDK, can be used.
  file(WRITE ${dir}/fresh.csproj "<Project Sdk=\"Microsoft.NET.Sdk\">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <RestorePackagesPath>${temp}/packages</RestorePackagesPath>
    <RestoreFallbackFolders>${home}/.nuget/packages</RestoreFallbackFolders>
    <RestoreAdditionalProjectSources>${root}/build/packages</RestoreAdditionalProjectSources>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include=\"${package}\" Version=\"${version}\" />
  </ItemGroup>
</Project>
")
  execute_process(COMMAND dotnet build ${dir} -c Release --nologo -v quiet COMMAND_ERROR_IS_FATAL ANY)
  cmake_language(CALL check_${name} dotnet ${dir}/bin/Release/net10.0/fresh.dll)
  execute_process(COMMAND dotnet publish ${dir} -c Release -r ${rid} --self-contained false -o ${dir}/published --nologo -v quiet
    COMMAND_ERROR_IS_FATAL ANY)
  cmake_language(CALL check_${name} ${dir}/published/fresh${exe})
endfunction()
function(check_embedding)
  execute_process(COMMAND ${CMAKE_COMMAND} "-DCOMMAND=${ARGN};${plugin}" -DEXPECTED=${root}/samples/embedding/expected.txt
    -P ${root}/tests/samples/compare.cmake COMMAND_ERROR_IS_FATAL ANY)
endfunction()
function(check_files program)
  list(APPEND ARGN --instance . --packed ../packed)
  list(JOIN ARGN "|" options)
  execute_process(COMMAND ${CMAKE_COMMAND} -DURT=${program} -DNO_OPTIONS=1 "-Doptions=${options}"
    -DSOURCE=${root}/samples/files/visits/Program.cs -DPROGRAM=${visits} -DDIR=${temp}/run/files
    -P ${root}/tests/urt/run.cmake COMMAND_ERROR_IS_FATAL ANY)
endfunction()
fresh_project(embedding Sevm ${root}/samples/embedding/csharp/Program.cs)
fresh_project(files Sevm.Bcl ${root}/samples/files/host/Program.cs ${root}/samples/files/host/GzipFileSystem.cs)
file(REMOVE_RECURSE ${temp})
message(STATUS "Sevm and Sevm.Bcl ${version} work on ${rid}")
