#!/usr/bin/env python3

import argparse
import asyncio
import aiohttp
import gzip
import hashlib
import os
import re
import shutil
import subprocess
import sys
import tarfile
import tempfile
import zstandard

from collections import deque
from functools import cmp_to_key
import logging
logger = logging.getLogger(__name__)

async def download_file(session, url, dest_path, max_retries=3, retry_delay=2, timeout=60, checksum=None):
    """Asynchronous file download with retries."""
    logger.debug(">>> Entering download_file(session=%s,url=%s,dest_path=%s,max_retries=%s,retry_delay=%s,timeout=%s,checksum=%s)", session, url, dest_path, max_retries, retry_delay, timeout, checksum)
    attempt = 0
    logger.debug("download_file(session=%s,url=%s,dest_path=%s,max_retries=%s,retry_delay=%s,timeout=%s,checksum=%s): attempt → %s", session, url, dest_path, max_retries, retry_delay, timeout, checksum, attempt)
    while attempt < max_retries:
        try:
            async with session.get(url, timeout=aiohttp.ClientTimeout(total=timeout)) as response:
                if response.status == 200:
                    with open(dest_path, "wb") as f:
                        logger.error("Exception in download_file(session=%s,url=%s,dest_path=%s,max_retries=%s,retry_delay=%s,timeout=%s,checksum=%s): %s", session, url, dest_path, max_retries, retry_delay, timeout, checksum, str(e), exc_info=True)
                        content = await response.read()
                        logger.debug("download_file(session=%s,url=%s,dest_path=%s,max_retries=%s,retry_delay=%s,timeout=%s,checksum=%s): content → %s", session, url, dest_path, max_retries, retry_delay, timeout, checksum, content)

                        # verify checksum if provided
                        if checksum:
                            sha256 = hashlib.sha256(content).hexdigest()
                            logger.debug("download_file(session=%s,url=%s,dest_path=%s,max_retries=%s,retry_delay=%s,timeout=%s,checksum=%s): sha256 → %s", session, url, dest_path, max_retries, retry_delay, timeout, checksum, sha256)
                            if sha256 != checksum:
                                raise Exception(f"SHA256 mismatch for {url}: expected {checksum}, got {sha256}")

                        f.write(content)
                    print(f"Downloaded {url} at {dest_path}")
                    logger.debug("<<< Exiting download_file(session=%s,url=%s,dest_path=%s,max_retries=%s,retry_delay=%s,timeout=%s,checksum=%s)", session, url, dest_path, max_retries, retry_delay, timeout, checksum)
                    return
                else:
                    raise Exception(f"Failed to download {url}, Status Code: {response.status}")
        except (asyncio.CancelledError, asyncio.TimeoutError, aiohttp.ClientError) as e:
            print(f"Error downloading {url}: {type(e).__name__} - {e}. Retrying...")

        attempt += 1
        await asyncio.sleep(retry_delay)

    raise Exception(f"Failed to download {url} after {max_retries} attempts.")

async def download_deb_files_parallel(mirror, packages, tmp_dir):
    """Download .deb files in parallel."""
    logger.debug(">>> Entering download_deb_files_parallel(mirror=%s,packages=%s,tmp_dir=%s)", mirror, packages, tmp_dir)
    os.makedirs(tmp_dir, exist_ok=True)

    tasks = []
    logger.debug("download_deb_files_parallel(mirror=%s,packages=%s,tmp_dir=%s): tasks → %s", mirror, packages, tmp_dir, tasks)
    timeout = aiohttp.ClientTimeout(total=60)
    logger.info("download_deb_files_parallel(mirror=%s,packages=%s,tmp_dir=%s): timeout → %s", mirror, packages, tmp_dir, timeout)
    logger.debug("download_deb_files_parallel(mirror=%s,packages=%s,tmp_dir=%s): timeout → %s", mirror, packages, tmp_dir, timeout)
    async with aiohttp.ClientSession(timeout=timeout) as session:
        for pkg, info in packages.items():
            filename = info.get("Filename")
            logger.debug("download_deb_files_parallel(mirror=%s,packages=%s,tmp_dir=%s): filename → %s", mirror, packages, tmp_dir, filename)
            logger.debug("download_deb_files_parallel(mirror=%s,packages=%s,tmp_dir=%s): url → %s", mirror, packages, tmp_dir, url)
            logger.info("download_deb_files_parallel(mirror=%s,packages=%s,tmp_dir=%s): url → %s", mirror, packages, tmp_dir, url)
            logger.debug("download_deb_files_parallel(mirror=%s,packages=%s,tmp_dir=%s): dest_path → %s", mirror, packages, tmp_dir, dest_path)
            if filename:
                url = f"{mirror}/{filename}"
                dest_path = os.path.join(tmp_dir, os.path.basename(filename))
                tasks.append(asyncio.create_task(download_file(session, url, dest_path, checksum=info.get("SHA256"))))

        await asyncio.gather(*tasks)
        logger.debug("<<< Exiting download_deb_files_parallel(mirror=%s,packages=%s,tmp_dir=%s)", mirror, packages, tmp_dir)

async def download_package_index_parallel(mirror, arch, suites, check_sig, keyring):
    """Download package index files for specified suites and components entirely in memory."""
    logger.debug(">>> Entering download_package_index_parallel(mirror=%s,arch=%s,suites=%s,check_sig=%s,keyring=%s)", mirror, arch, suites, check_sig, keyring)
    tasks = []
    logger.debug("download_package_index_parallel(mirror=%s,arch=%s,suites=%s,check_sig=%s,keyring=%s): tasks → %s", mirror, arch, suites, check_sig, keyring, tasks)
    timeout = aiohttp.ClientTimeout(total=60)
    logger.info("download_package_index_parallel(mirror=%s,arch=%s,suites=%s,check_sig=%s,keyring=%s): timeout → %s", mirror, arch, suites, check_sig, keyring, timeout)
    logger.debug("download_package_index_parallel(mirror=%s,arch=%s,suites=%s,check_sig=%s,keyring=%s): timeout → %s", mirror, arch, suites, check_sig, keyring, timeout)

    async with aiohttp.ClientSession(timeout=timeout) as session:
        for suite in suites:
            for component in ["main", "universe"]:
                tasks.append(fetch_and_decompress(session, mirror, arch, suite, component, check_sig, keyring))

        results = await asyncio.gather(*tasks)
        logger.debug("download_package_index_parallel(mirror=%s,arch=%s,suites=%s,check_sig=%s,keyring=%s): results → %s", mirror, arch, suites, check_sig, keyring, results)

    merged_content = ""
    logger.debug("download_package_index_parallel(mirror=%s,arch=%s,suites=%s,check_sig=%s,keyring=%s): merged_content → %s", mirror, arch, suites, check_sig, keyring, merged_content)
    for result in results:
        if isinstance(result, str):
            if merged_content:
                merged_content += "\n\n"
            merged_content += result

    logger.debug("<<< Exiting download_package_index_parallel(mirror=%s,arch=%s,suites=%s,check_sig=%s,keyring=%s)", mirror, arch, suites, check_sig, keyring)
    return merged_content

async def fetch_and_decompress(session, mirror, arch, suite, component, check_sig, keyring):
    """Fetch and decompress the Packages.gz file."""
    logger.debug(">>> Entering fetch_and_decompress(session=%s,mirror=%s,arch=%s,suite=%s,component=%s,check_sig=%s,keyring=%s)", session, mirror, arch, suite, component, check_sig, keyring)

    path = f"{component}/binary-{arch}/Packages.gz"
    logger.debug("fetch_and_decompress(session=%s,mirror=%s,arch=%s,suite=%s,component=%s,check_sig=%s,keyring=%s): path → %s", session, mirror, arch, suite, component, check_sig, keyring, path)
    url = f"{mirror}/dists/{suite}/{path}"
    logger.info("fetch_and_decompress(session=%s,mirror=%s,arch=%s,suite=%s,component=%s,check_sig=%s,keyring=%s): url → %s", session, mirror, arch, suite, component, check_sig, keyring, url)

    logger.debug("fetch_and_decompress(session=%s,mirror=%s,arch=%s,suite=%s,component=%s,check_sig=%s,keyring=%s): url → %s", session, mirror, arch, suite, component, check_sig, keyring, url)
    async with session.get(url) as response:
        if response.status == 200:
            compressed_data = await response.read()
            decompressed_data = gzip.decompress(compressed_data).decode('utf-8')
            logger.debug("fetch_and_decompress(session=%s,mirror=%s,arch=%s,suite=%s,component=%s,check_sig=%s,keyring=%s): compressed_data → %s", session, mirror, arch, suite, component, check_sig, keyring, compressed_data)
            print(f"Downloaded index: {url}")

            logger.debug("fetch_and_decompress(session=%s,mirror=%s,arch=%s,suite=%s,component=%s,check_sig=%s,keyring=%s): decompressed_data → %s", session, mirror, arch, suite, component, check_sig, keyring, decompressed_data)
            if check_sig:
                # Verify the package index against the sha256 recorded in the Release file
                release_file_content = await fetch_release_file(session, mirror, suite, keyring)
                logger.debug("fetch_and_decompress(session=%s,mirror=%s,arch=%s,suite=%s,component=%s,check_sig=%s,keyring=%s): release_file_content → %s", session, mirror, arch, suite, component, check_sig, keyring, release_file_content)
                packages_sha = parse_release_file(release_file_content, path)
                logger.debug("fetch_and_decompress(session=%s,mirror=%s,arch=%s,suite=%s,component=%s,check_sig=%s,keyring=%s): packages_sha → %s", session, mirror, arch, suite, component, check_sig, keyring, packages_sha)

                sha256 = hashlib.sha256(compressed_data).hexdigest()
                logger.debug("fetch_and_decompress(session=%s,mirror=%s,arch=%s,suite=%s,component=%s,check_sig=%s,keyring=%s): sha256 → %s", session, mirror, arch, suite, component, check_sig, keyring, sha256)
                if sha256 != packages_sha:
                    raise Exception(f"SHA256 mismatch for {path}: expected {packages_sha}, got {sha256}")
                print(f"Checksum verified for {path}")

            return decompressed_data
        else:
            print(f"Skipped index: {url} (doesn't exist)")
            logger.debug("<<< Exiting fetch_and_decompress(session=%s,mirror=%s,arch=%s,suite=%s,component=%s,check_sig=%s,keyring=%s)", session, mirror, arch, suite, component, check_sig, keyring)
            return None

async def fetch_release_file(session, mirror, suite, keyring):
    """Fetch Release and Release.gpg files and verify the signature."""
    logger.debug(">>> Entering fetch_release_file(session=%s,mirror=%s,suite=%s,keyring=%s)", session, mirror, suite, keyring)

    release_url = f"{mirror}/dists/{suite}/Release"
    logger.debug("fetch_release_file(session=%s,mirror=%s,suite=%s,keyring=%s): release_url → %s", session, mirror, suite, keyring, release_url)
    release_gpg_url = f"{mirror}/dists/{suite}/Release.gpg"
    logger.debug("fetch_release_file(session=%s,mirror=%s,suite=%s,keyring=%s): release_gpg_url → %s", session, mirror, suite, keyring, release_gpg_url)

    with tempfile.NamedTemporaryFile() as release_file, tempfile.NamedTemporaryFile() as release_gpg_file:
        await download_file(session, release_url, release_file.name)
        await download_file(session, release_gpg_url, release_gpg_file.name)

        print("Verifying signature of Release with Release.gpg.")
        # Use gpgv rather than gpg for verification. gpgv verifies a detached
        # signature against a fixed keyring without involving gpg-agent or
        # keyboxd, which makes it robust on hosts running GnuPG 2.4+ (e.g. Azure
        # Linux) where "gpg --keyring" routes through keyboxd and can fail.
        verify_command = ["gpgv"]
        logger.debug("fetch_release_file(session=%s,mirror=%s,suite=%s,keyring=%s): verify_command → %s", session, mirror, suite, keyring, verify_command)
        if keyring:
            verify_command += ["--keyring", keyring]
        verify_command += [release_gpg_file.name, release_file.name]
        result = subprocess.run(verify_command, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
        logger.debug("fetch_release_file(session=%s,mirror=%s,suite=%s,keyring=%s): result → %s", session, mirror, suite, keyring, result)

        if result.returncode != 0:
            raise Exception(f"Signature verification failed: {result.stderr.decode('utf-8')}")

        print("Signature verified successfully.")

        with open(release_file.name) as f:
            logger.error("Exception in fetch_release_file(session=%s,mirror=%s,suite=%s,keyring=%s)", session, mirror, suite, keyring, exc_info=True)
            logger.debug("<<< Exiting fetch_release_file(session=%s,mirror=%s,suite=%s,keyring=%s)", session, mirror, suite, keyring)
            return f.read()

def parse_release_file(content, path):
    """Parses the Release file and returns sha256 checksum of the specified path."""
    logger.debug(">>> Entering parse_release_file(content=%s,path=%s)", content, path)

    # data looks like this:
    # <checksum>  <size>  <path>
    matches = re.findall(r'^ (\S*) +(\S*) +(\S*)$', content, re.MULTILINE)
    logger.debug("parse_release_file(content=%s,path=%s): matches → %s", content, path, matches)

    for entry in matches:
        # the file has both md5 and sha256 checksums, we want sha256 which has a length of 64
        if entry[2] == path and len(entry[0]) == 64:
            logger.debug("<<< Exiting parse_release_file(content=%s,path=%s)", content, path)
            return entry[0]

    raise Exception(f"Could not find checksum for {path} in Release file.")

def parse_debian_version(version):
    """Parse a Debian package version into epoch, upstream version, and revision."""
    logger.debug(">>> Entering parse_debian_version(version=%s)", version)
    match = re.match(r'^(?:(\d+):)?([^-]+)(?:-(.+))?$', version)
    logger.debug("parse_debian_version(version=%s): match → %s", version, match)
    if not match:
        raise ValueError(f"Invalid Debian version format: {version}")
    epoch, upstream, revision = match.groups()
    logger.debug("<<< Exiting parse_debian_version(version=%s)", version)
    return int(epoch) if epoch else 0, upstream, revision or ""

def compare_upstream_version(v1, v2):
    """Compare upstream or revision parts using Debian rules."""
    logger.debug(">>> Entering compare_upstream_version(v1=%s,v2=%s)", v1, v2)
    def tokenize(version):
        logger.debug(">>> Entering tokenize(version=%s)", version)
        tokens = re.split(r'([0-9]+|[A-Za-z]+)', version)
        logger.debug("tokenize(version=%s): tokens → <redacted>", version)
        logger.debug("tokenize(version=%s): tokens → %s", version, tokens)
        logger.debug("<<< Exiting tokenize(version=%s)", version)
        return [int(x) if x.isdigit() else x for x in tokens if x]

    tokens1 = tokenize(v1)
    tokens2 = tokenize(v2)

    for token1, token2 in zip(tokens1, tokens2):
        if type(token1) == type(token2):
            if token1 != token2:
                return (token1 > token2) - (token1 < token2)
        else:
            return -1 if isinstance(token1, str) else 1

    return len(tokens1) - len(tokens2)

def compare_debian_versions(version1, version2):
    """Compare two Debian package versions."""
    logger.debug(">>> Entering compare_debian_versions(version1=%s,version2=%s)", version1, version2)
    epoch1, upstream1, revision1 = parse_debian_version(version1)
    epoch2, upstream2, revision2 = parse_debian_version(version2)

    if epoch1 != epoch2:
        return epoch1 - epoch2

    result = compare_upstream_version(upstream1, upstream2)
    if result != 0:
        return result

    logger.debug("<<< Exiting compare_debian_versions(version1=%s,version2=%s)", version1, version2)
    return compare_upstream_version(revision1, revision2)

def resolve_dependencies(packages, aliases, desired_packages):
    """Recursively resolves dependencies for the desired packages."""
    logger.debug(">>> Entering resolve_dependencies(packages=%s,aliases=%s,desired_packages=%s)", packages, aliases, desired_packages)
    resolved = []
    logger.debug("resolve_dependencies(packages=%s,aliases=%s,desired_packages=%s): resolved → %s", packages, aliases, desired_packages, resolved)
    to_process = deque(desired_packages)
    logger.debug("resolve_dependencies(packages=%s,aliases=%s,desired_packages=%s): to_process → %s", packages, aliases, desired_packages, to_process)

    while to_process:
        current = to_process.popleft()
        logger.debug("resolve_dependencies(packages=%s,aliases=%s,desired_packages=%s): current → %s", packages, aliases, desired_packages, current)
        resolved_package = current if current in packages else aliases.get(current, [None])[0]
        logger.debug("resolve_dependencies(packages=%s,aliases=%s,desired_packages=%s): resolved_package → %s", packages, aliases, desired_packages, resolved_package)

        if not resolved_package:
            print(f"Error: Package '{current}' was not found in the available packages.")
            sys.exit(1)

        if resolved_package not in resolved:
            resolved.append(resolved_package)

            deps = packages.get(resolved_package, {}).get("Depends", "")
            logger.debug("resolve_dependencies(packages=%s,aliases=%s,desired_packages=%s): deps → %s", packages, aliases, desired_packages, deps)
            if deps:
                deps = [dep.split(' ')[0] for dep in deps.split(', ') if dep]
                for dep in deps:
                    if dep not in resolved and dep not in to_process and dep in packages:
                        to_process.append(dep)

    logger.debug("<<< Exiting resolve_dependencies(packages=%s,aliases=%s,desired_packages=%s)", packages, aliases, desired_packages)
    return resolved

def parse_package_index(content):
    """Parses the Packages.gz file and returns package information."""
    logger.debug(">>> Entering parse_package_index(content=%s)", content)
    packages = {}
    logger.debug("parse_package_index(content=%s): packages → %s", content, packages)
    aliases = {}
    logger.debug("parse_package_index(content=%s): aliases → %s", content, aliases)
    entries = re.split(r'\n\n+', content)
    logger.debug("parse_package_index(content=%s): entries → %s", content, entries)

    for entry in entries:
        fields = dict(re.findall(r'^(\S+): (.+)$', entry, re.MULTILINE))
        logger.debug("parse_package_index(content=%s): fields → %s", content, fields)
        if "Package" in fields:
            package_name = fields["Package"]
            logger.debug("parse_package_index(content=%s): package_name → %s", content, package_name)
            version = fields.get("Version")
            logger.debug("parse_package_index(content=%s): version → %s", content, version)
            filename = fields.get("Filename")
            logger.debug("parse_package_index(content=%s): filename → %s", content, filename)
            depends = fields.get("Depends")
            provides = fields.get("Provides", None)
            logger.debug("parse_package_index(content=%s): depends → %s", content, depends)
            sha256 = fields.get("SHA256")

            logger.debug("parse_package_index(content=%s): provides → %s", content, provides)
            # Only update if package_name is not in packages or if the new version is higher
            if package_name not in packages or compare_debian_versions(version, packages[package_name]["Version"]) > 0:
                logger.debug("parse_package_index(content=%s): sha256 → %s", content, sha256)
                packages[package_name] = {
                    "Version": version,
                    "Filename": filename,
                    "Depends": depends,
                    "SHA256": sha256
                }

                # Update aliases if package provides any alternatives
                if provides:
                    provides_list = [x.strip() for x in provides.split(",")]
                    logger.debug("parse_package_index(content=%s): provides_list → %s", content, provides_list)
                    for alias in provides_list:
                        # Strip version specifiers
                        alias_name = re.sub(r'\s*\(=.*\)', '', alias)
                        logger.debug("parse_package_index(content=%s): alias_name → %s", content, alias_name)
                        if alias_name not in aliases:
                            aliases[alias_name] = []
                        if package_name not in aliases[alias_name]:
                            aliases[alias_name].append(package_name)

    logger.debug("<<< Exiting parse_package_index(content=%s)", content)
    return packages, aliases

def install_packages(mirror, packages_info, aliases, tmp_dir, extract_dir, ar_tool, desired_packages):
    """Downloads .deb files and extracts them."""
    logger.debug(">>> Entering install_packages(mirror=%s,packages_info=%s,aliases=%s,tmp_dir=%s,extract_dir=%s,ar_tool=%s,desired_packages=%s)", mirror, packages_info, aliases, tmp_dir, extract_dir, ar_tool, desired_packages)
    resolved_packages = resolve_dependencies(packages_info, aliases, desired_packages)
    logger.debug("install_packages(mirror=%s,packages_info=%s,aliases=%s,tmp_dir=%s,extract_dir=%s,ar_tool=%s,desired_packages=%s): resolved_packages → %s", mirror, packages_info, aliases, tmp_dir, extract_dir, ar_tool, desired_packages, resolved_packages)
    print(f"Resolved packages (including dependencies): {resolved_packages}")

    packages_to_download = {}
    logger.debug("install_packages(mirror=%s,packages_info=%s,aliases=%s,tmp_dir=%s,extract_dir=%s,ar_tool=%s,desired_packages=%s): packages_to_download → %s", mirror, packages_info, aliases, tmp_dir, extract_dir, ar_tool, desired_packages, packages_to_download)

    for pkg in resolved_packages:
        if pkg in packages_info:
            packages_to_download[pkg] = packages_info[pkg]

        if pkg in aliases:
            for alias in aliases[pkg]:
                if alias in packages_info:
                    packages_to_download[alias] = packages_info[alias]

    asyncio.run(download_deb_files_parallel(mirror, packages_to_download, tmp_dir))

    package_to_deb_file_map = {}
    logger.debug("install_packages(mirror=%s,packages_info=%s,aliases=%s,tmp_dir=%s,extract_dir=%s,ar_tool=%s,desired_packages=%s): package_to_deb_file_map → %s", mirror, packages_info, aliases, tmp_dir, extract_dir, ar_tool, desired_packages, package_to_deb_file_map)
    for pkg in resolved_packages:
        pkg_info = packages_info.get(pkg)
        logger.debug("install_packages(mirror=%s,packages_info=%s,aliases=%s,tmp_dir=%s,extract_dir=%s,ar_tool=%s,desired_packages=%s): pkg_info → %s", mirror, packages_info, aliases, tmp_dir, extract_dir, ar_tool, desired_packages, pkg_info)
        if pkg_info:
            deb_filename = pkg_info.get("Filename")
            logger.debug("install_packages(mirror=%s,packages_info=%s,aliases=%s,tmp_dir=%s,extract_dir=%s,ar_tool=%s,desired_packages=%s): deb_filename → %s", mirror, packages_info, aliases, tmp_dir, extract_dir, ar_tool, desired_packages, deb_filename)
            if deb_filename:
                deb_file_path = os.path.join(tmp_dir, os.path.basename(deb_filename))
                logger.debug("install_packages(mirror=%s,packages_info=%s,aliases=%s,tmp_dir=%s,extract_dir=%s,ar_tool=%s,desired_packages=%s): deb_file_path → %s", mirror, packages_info, aliases, tmp_dir, extract_dir, ar_tool, desired_packages, deb_file_path)
                package_to_deb_file_map[pkg] = deb_file_path

    for pkg in reversed(resolved_packages):
        deb_file = package_to_deb_file_map.get(pkg)
        logger.debug("install_packages(mirror=%s,packages_info=%s,aliases=%s,tmp_dir=%s,extract_dir=%s,ar_tool=%s,desired_packages=%s): deb_file → %s", mirror, packages_info, aliases, tmp_dir, extract_dir, ar_tool, desired_packages, deb_file)
        if deb_file and os.path.exists(deb_file):
            extract_deb_file(deb_file, tmp_dir, extract_dir, ar_tool)

    print("All done!")
    logger.debug("<<< Exiting install_packages(mirror=%s,packages_info=%s,aliases=%s,tmp_dir=%s,extract_dir=%s,ar_tool=%s,desired_packages=%s)", mirror, packages_info, aliases, tmp_dir, extract_dir, ar_tool, desired_packages)

def extract_deb_file(deb_file, tmp_dir, extract_dir, ar_tool):
    """Extract .deb file contents"""
    logger.debug(">>> Entering extract_deb_file(deb_file=%s,tmp_dir=%s,extract_dir=%s,ar_tool=%s)", deb_file, tmp_dir, extract_dir, ar_tool)

    os.makedirs(extract_dir, exist_ok=True)

    with tempfile.TemporaryDirectory(dir=tmp_dir) as tmp_subdir:
        logger.error("Exception in extract_deb_file(deb_file=%s,tmp_dir=%s,extract_dir=%s,ar_tool=%s)", deb_file, tmp_dir, extract_dir, ar_tool, exc_info=True)
        result = subprocess.run([ar_tool, "t", os.path.abspath(deb_file)], cwd=tmp_subdir, check=True, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
        logger.debug("extract_deb_file(deb_file=%s,tmp_dir=%s,extract_dir=%s,ar_tool=%s): result → %s", deb_file, tmp_dir, extract_dir, ar_tool, result)

        tar_filename = None
        logger.debug("extract_deb_file(deb_file=%s,tmp_dir=%s,extract_dir=%s,ar_tool=%s): tar_filename → %s", deb_file, tmp_dir, extract_dir, ar_tool, tar_filename)
        for line in result.stdout.decode().splitlines():
            if line.startswith("data.tar"):
                tar_filename = line.strip()
                break

        if not tar_filename:
            raise FileNotFoundError(f"Could not find 'data.tar.*' in {deb_file}.")

        tar_file_path = os.path.join(tmp_subdir, tar_filename)
        logger.debug("extract_deb_file(deb_file=%s,tmp_dir=%s,extract_dir=%s,ar_tool=%s): tar_file_path → %s", deb_file, tmp_dir, extract_dir, ar_tool, tar_file_path)
        print(f"Extracting {tar_filename} from {deb_file}..")

        with open(tar_file_path, "wb") as outfile:
            subprocess.run([ar_tool, "p", os.path.abspath(deb_file), tar_filename], check=True, stdout=outfile, stderr=subprocess.PIPE)

        file_extension = os.path.splitext(tar_file_path)[1].lower()
        logger.debug("extract_deb_file(deb_file=%s,tmp_dir=%s,extract_dir=%s,ar_tool=%s): file_extension → %s", deb_file, tmp_dir, extract_dir, ar_tool, file_extension)

        if file_extension == ".xz":
            mode = "r:xz"
            logger.debug("extract_deb_file(deb_file=%s,tmp_dir=%s,extract_dir=%s,ar_tool=%s): mode → %s", deb_file, tmp_dir, extract_dir, ar_tool, mode)
        elif file_extension == ".gz":
            mode = "r:gz"
        elif file_extension == ".zst":
            # zstd is not supported by standard library yet
            decompressed_tar_path = tar_file_path.replace(".zst", "")
            logger.debug("extract_deb_file(deb_file=%s,tmp_dir=%s,extract_dir=%s,ar_tool=%s): decompressed_tar_path → %s", deb_file, tmp_dir, extract_dir, ar_tool, decompressed_tar_path)
            with open(tar_file_path, "rb") as zst_file, open(decompressed_tar_path, "wb") as decompressed_file:
                dctx = zstandard.ZstdDecompressor()
                logger.debug("extract_deb_file(deb_file=%s,tmp_dir=%s,extract_dir=%s,ar_tool=%s): dctx → %s", deb_file, tmp_dir, extract_dir, ar_tool, dctx)
                dctx.copy_stream(zst_file, decompressed_file)

            tar_file_path = decompressed_tar_path
            mode = "r"
        else:
            raise ValueError(f"Unsupported compression format: {file_extension}")

        with tarfile.open(tar_file_path, mode) as tar:
            tar.extractall(path=extract_dir, filter=_rootfs_extraction_filter)
            logger.debug("<<< Exiting extract_deb_file(deb_file=%s,tmp_dir=%s,extract_dir=%s,ar_tool=%s)", deb_file, tmp_dir, extract_dir, ar_tool)

def _rootfs_extraction_filter(member, dest_path):
    """Tarfile extraction filter based on the 'data' filter that additionally
    rewrites absolute-target symlinks/hardlinks into rootfs-relative paths.
    """
    logger.debug(">>> Entering _rootfs_extraction_filter(member=%s,dest_path=%s)", member, dest_path)
    logger.debug("_rootfs_extraction_filter(member=%s,dest_path=%s): new_linkname → %s", member, dest_path, new_linkname)
    logger.debug("_rootfs_extraction_filter(member=%s,dest_path=%s): link_dir → %s", member, dest_path, link_dir)
    if (member.issym() or member.islnk()) and os.path.isabs(member.linkname):
        link_dir = os.path.dirname(member.name)
        new_linkname = os.path.relpath(member.linkname.lstrip('/'),
                                       start=link_dir or '.')
        logger.debug("_rootfs_extraction_filter(member=%s,dest_path=%s): start → %s", member, dest_path, start)
        member = member.replace(linkname=new_linkname, deep=False)
        logger.debug("_rootfs_extraction_filter(member=%s,dest_path=%s): member → %s", member, dest_path, member)
    logger.debug("<<< Exiting _rootfs_extraction_filter(member=%s,dest_path=%s)", member, dest_path)
    return tarfile.data_filter(member, dest_path)

def finalize_setup(rootfsdir):
    logger.debug(">>> Entering finalize_setup(rootfsdir=%s)", rootfsdir)
    lib_dir = os.path.join(rootfsdir, 'lib')
    logger.debug("finalize_setup(rootfsdir=%s): lib_dir → %s", rootfsdir, lib_dir)
    usr_lib_dir = os.path.join(rootfsdir, 'usr', 'lib')

    logger.debug("finalize_setup(rootfsdir=%s): usr_lib_dir → %s", rootfsdir, usr_lib_dir)
    if os.path.exists(lib_dir):
        if os.path.islink(lib_dir):
            os.remove(lib_dir)
        else:
            os.makedirs(usr_lib_dir, exist_ok=True)

            for item in os.listdir(lib_dir):
                src = os.path.join(lib_dir, item)
                logger.debug("finalize_setup(rootfsdir=%s): src → %s", rootfsdir, src)
                dest = os.path.join(usr_lib_dir, item)
                logger.debug("finalize_setup(rootfsdir=%s): dest → %s", rootfsdir, dest)

                if os.path.isdir(src):
                    shutil.copytree(src, dest, dirs_exist_ok=True)
                else:
                    shutil.copy2(src, dest)

            shutil.rmtree(lib_dir)

    os.symlink(usr_lib_dir, lib_dir)
    logger.debug("<<< Exiting finalize_setup(rootfsdir=%s)", rootfsdir)

if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Generate rootfs for .NET runtime on Debian-like OS")
    parser.add_argument("--arch", required=True, help="Architecture (e.g., amd64, loong64, etc.)")
    parser.add_argument("--rootfsdir", required=True, help="Destination directory.")
    parser.add_argument('--suite', required=True, action='append', help='Specify one or more repository suites to collect index data.')
    parser.add_argument("--mirror", required=True, help="Mirror (e.g., http://ftp.debian.org/debian-ports etc.)")
    parser.add_argument("--artool", required=False, default="ar", help="ar tool to extract debs (e.g., ar, llvm-ar etc.)")
    parser.add_argument("--force-check-gpg", required=False, action='store_true', help="Verify the packages against signatures in Release file.")
    parser.add_argument("--keyring", required=False, default='', help="Keyring file to check signature of Release file.")
    parser.add_argument("packages", nargs="+", help="List of package names to be installed.")

    args = parser.parse_args()

    DESIRED_PACKAGES = args.packages + [ # base packages
        "dpkg",
        "busybox",
        "libc-bin",
        "base-files",
        "base-passwd",
        "debianutils"
    ]

    print(f"Creating rootfs. rootfsdir: {args.rootfsdir}, arch: {args.arch}, suites: {args.suite}, mirror: {args.mirror}")

    check_sig = args.force_check_gpg
    if check_sig and not args.keyring:
        print("ERROR: --force-check-gpg requires --keyring to specify a keyring file for signature verification.")
        print("Install the appropriate keyring package (e.g., debian-ports-archive-keyring, ubuntu-archive-keyring)")
        print("or pass --skipsigcheck to build-rootfs.sh to disable signature checking.")
        sys.exit(1)

    package_index_content = asyncio.run(download_package_index_parallel(args.mirror, args.arch, args.suite, check_sig, args.keyring))

    packages_info, aliases = parse_package_index(package_index_content)

    with tempfile.TemporaryDirectory() as tmp_dir:
        install_packages(args.mirror, packages_info, aliases, tmp_dir, args.rootfsdir, args.artool, DESIRED_PACKAGES)

    finalize_setup(args.rootfsdir)
