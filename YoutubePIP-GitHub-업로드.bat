@echo off
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul
title YoutubePIP - GitHub 업로드

set "TARGET=https://github.com/CHAN-0308/youtubepip.git"
set "RESULT=1"
pushd "%~dp0" 2>nul || (
    echo [오류] 배치 파일이 있는 폴더를 열 수 없습니다.
    pause
    exit /b 1
)

where git.exe >nul 2>&1 || (
    echo [오류] Git for Windows를 설치한 뒤 다시 실행하세요.
    goto finish
)
if not exist ".git" goto wrongRepo
set "ON_MAIN="
for /f "delims=" %%B in ('git symbolic-ref -q HEAD') do if "%%B"=="refs/heads/main" set "ON_MAIN=1"
if not defined ON_MAIN goto wrongRepo
set "MATCHED="
for /f "delims=" %%U in ('git remote get-url --push --all origin') do (
    if not "%%U"=="%TARGET%" goto wrongRepo
    set "MATCHED=1"
)
if not defined MATCHED goto wrongRepo
for %%S in (MERGE_HEAD CHERRY_PICK_HEAD REVERT_HEAD rebase-merge rebase-apply sequencer) do (
    if exist ".git\%%S" (
        echo [중단] 진행 중인 Git 작업을 완료한 후 다시 실행하세요.
        goto finish
    )
)

echo [업로드 대상] CHAN-0308/youtubepip  ^(main^)
echo.
echo [추가, 수정, 삭제된 파일]
git -c core.quotepath=false --no-pager status --short --untracked-files=all || goto finish
git show-ref --verify --quiet refs/remotes/origin/main
if not errorlevel 1 (
    echo.
    echo [아직 업로드되지 않은 로컬 커밋]
    git --no-pager log --oneline origin/main..HEAD || goto finish
)
echo.
choice /C YN /N /M "위 변경 사항을 모두 커밋하고 GitHub에 올릴까요? [Y/N] "
if not "%ERRORLEVEL%"=="1" (
    echo 취소했습니다.
    set "RESULT=0"
    goto finish
)

git add -A -- . || goto finish
git diff --cached --quiet --exit-code
if errorlevel 2 goto finish
if errorlevel 1 (
    git commit -m "Update YoutubePIP (%date% %time:~0,8%)" || goto finish
) else (
    echo 새로 커밋할 변경 사항이 없습니다. 기존 커밋을 확인합니다.
)

git push origin HEAD:refs/heads/main
if errorlevel 1 (
    echo [실패] 로컬 커밋은 보존됩니다. 로그인 상태와 원격 변경 사항을 확인한 후 다시 실행하세요.
    goto finish
)
echo [완료] https://github.com/CHAN-0308/youtubepip
set "RESULT=0"
goto finish

:wrongRepo
echo [중단] youtubepip 저장소의 main 브랜치와 origin 업로드 주소를 확인하세요.
echo [예상 주소] %TARGET%

:finish
if not "%RESULT%"=="0" echo 업로드를 완료하지 못했습니다.
popd
pause
exit /b %RESULT%
