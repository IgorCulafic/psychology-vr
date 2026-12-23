"""Install pinned model/runtime downloads and validate an extracted Windows release."""
import argparse
import copy
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import time
import urllib.request
import zipfile

ROOT=Path(__file__).resolve().parents[1]
MODEL_PREFIX='Qwen3.8-27B-Uncensored-HauhauCS-Aggressive-'
HARDWARE_PRESETS={
    'quality':dict(llm_model_path='.cache/models/qwen/'+MODEL_PREFIX+'IQ4_XS.gguf',llm_gpu_layers=48),
    'rtx4090':dict(llm_model_path='.cache/models/qwen/'+MODEL_PREFIX+'IQ3_M.gguf',llm_gpu_layers=32),
    'fast9b':dict(llm_model_path='.cache/models/qwen9b/Qwen3.5-9B-Uncensored-HauhauCS-Aggressive-Q6_K.gguf',llm_gpu_layers=99),
}


def resolve_preset(requested,total_bytes):
    if requested not in ('auto',*HARDWARE_PRESETS):raise RuntimeError('Unknown hardware_preset; choose auto, quality, rtx4090 or fast9b in PC Settings.cmd.')
    if total_bytes<23*1024**3:raise RuntimeError('These BF16 speech presets require a single NVIDIA GPU with at least 24 GB VRAM.')
    return ('quality' if total_bytes>=30*1024**3 else 'rtx4090') if requested=='auto' else requested


def gpu_properties():
    import torch
    if not torch.cuda.is_available():raise RuntimeError('An NVIDIA GPU and current NVIDIA driver are required.')
    properties=torch.cuda.get_device_properties(0)
    return properties.name,properties.total_memory


SPEECH_PROVIDERS=('higgs','windows','api','none')


def selected_manifest(manifest,config):
    selected=copy.deepcopy(manifest)
    runtime_profile=config.get('llm_runtime_profile')
    if runtime_profile:
        runtime=selected.get('runtime_profiles',{}).get(runtime_profile)
        if not isinstance(runtime,list):raise RuntimeError('Unknown dialogue runtime profile in configuration.')
        selected['runtimes']=[r for r in selected['runtimes'] if r['destination']!='.tools/llama']+copy.deepcopy(runtime)
    model_path=config.get('llm_model_path',HARDWARE_PRESETS['quality']['llm_model_path'])
    if config.get('dialogue_model'):
        catalog=json.loads((ROOT/'services/dialogue-models.json').read_text(encoding='utf-8'))['models']
        choice=next((m for m in catalog if m['id']==config['dialogue_model']),None)
        if choice is None:raise RuntimeError('Unknown dialogue_model in configuration.')
        model_path=choice['model_path']
        if choice['id']=='bonsai':selected['runtimes']+=copy.deepcopy(selected['bonsai_runtimes'])
    model=selected['models'][0]
    for variant in [model,*selected.get('dialogue_variants',[])]:
        if any(model_path==variant['destination']+'/'+f['name'] for f in variant['files']):
            selected['models'][0]=copy.deepcopy(variant)
            if config.get('llm_mtp') is False:
                selected['models'][0]['files']=[f for f in selected['models'][0]['files'] if not f['name'].startswith('mtp-')]
            # Install only the speech and transcription engines used by this profile.
            speech=config.get('tts_provider','higgs')
            if speech!='higgs':
                selected['models']=[m for m in selected['models'] if not m['destination'].startswith('.cache/higgs')]
            transcription=config.get('stt_provider','faster-whisper')
            stt_path=config.get('stt_model','.cache/whisper/large-v3-turbo')
            selected['models']=[m for m in selected['models'] if not m['destination'].startswith('.cache/whisper/') or
                                (transcription=='faster-whisper' and m['destination']==stt_path)]
            if transcription=='faster-whisper' and not any(m['destination']==stt_path for m in selected['models']):
                transcriber=next((m for m in selected.get('auxiliary_models',[]) if m['destination']==stt_path),None)
                if transcriber is None:raise RuntimeError('Configured transcription model is not in the download manifest.')
                selected['models'].append(copy.deepcopy(transcriber))
            if config.get('lip_sync_provider','rhubarb')!='rhubarb':
                selected['runtimes']=[r for r in selected['runtimes'] if 'Rhubarb' not in r['name']]
            return selected
    raise RuntimeError('Configured dialogue model is not in the download manifest. Select a supported preset in PC Settings.cmd.')


def contained(root,relative):
    path=(root/relative).resolve()
    if not path.is_relative_to(root.resolve()):raise ValueError('Path leaves the application folder')
    return path


def digest(path):
    with path.open('rb') as stream:return hashlib.file_digest(stream,'sha256').hexdigest()


def extract(archive,destination):
    with zipfile.ZipFile(archive) as bundle:
        for member in bundle.infolist():contained(destination,member.filename)
        bundle.extractall(destination)


def download_runtime(entry):
    destination=contained(ROOT,entry['destination'])
    executable=contained(ROOT,entry['executable'])
    if executable.is_file() and all(contained(ROOT,p).is_file() for p in entry.get('required',[])):return
    destination.mkdir(parents=True,exist_ok=True)
    archive=destination/entry['name']
    if not archive.is_file() or digest(archive)!=entry['sha256']:
        temporary=archive.with_suffix('.download')
        print('Downloading '+entry['name'],flush=True)
        urllib.request.urlretrieve(entry['url'],temporary)
        if digest(temporary)!=entry['sha256']:raise ValueError('Runtime checksum mismatch: '+entry['name'])
        temporary.replace(archive)
    extract(archive,destination)


class MissingInstallFiles(RuntimeError):
    """The selected profile needs files that setup can install."""


class MissingPythonDependencies(RuntimeError):
    """The managed Python environment is missing a required package."""


def validate_files(manifest,full=False):
    for model in manifest['models']:
        for entry in model['files']:
            path=contained(ROOT,model['destination']+'/'+entry['name'])
            if not path.is_file() or path.stat().st_size!=entry['bytes']:
                raise MissingInstallFiles('Missing or incomplete model: '+str(path)+'; rerun Setup.cmd.')
            if full and digest(path)!=entry['sha256']:raise RuntimeError('Model checksum mismatch: '+str(path))
    for runtime in manifest['runtimes']:
        for file in [runtime['executable'],*runtime.get('required',[])]:
            if not contained(ROOT,file).is_file():raise MissingInstallFiles('Missing runtime: '+file)


def configure(preset=None,model=None):
    config_path=ROOT/'services/config.local.json'
    original=config_path.read_bytes() if config_path.exists() else None
    try:
        existing=json.loads(original.decode('utf-8-sig')) if original is not None else {}
    except (ValueError,UnicodeError) as error:
        raise RuntimeError('services/config.local.json is not valid JSON. Correct it or rename it to keep a backup, then rerun Setup.cmd.') from error
    if not isinstance(existing,dict):
        raise RuntimeError('services/config.local.json must contain a JSON object. Rename it to keep a backup, then rerun Setup.cmd.')
    profile=existing.get('hardware_profile')
    replaced=original is not None and (profile not in (None,'rtx4090','rtx4090-fast') or existing.get('tts_provider','higgs') not in SPEECH_PROVIDERS)
    if replaced:
        # A profile or voice that this version no longer has. Start again from the default cloned voices; the old file is backed up below.
        print('The saved profile or voice is no longer available. Switching to the RTX 4090 profile with the cloned Montenegrin voices.',flush=True)
        existing={}
    if original is None or replaced:
        candidates=['config.rtx4090.json']
    elif profile in ('rtx4090','rtx4090-fast'):
        candidates=[f'config.{profile}.json','config.rtx4090.example.json','config.expressive.example.json']
    else:
        # Existing configs predating hardware profiles retain their tuned behaviour.
        candidates=['config.expressive.example.json']
    defaults_path=next((ROOT/'services'/name for name in candidates if (ROOT/'services'/name).exists()),None)
    if defaults_path is None:raise RuntimeError('Default configuration template is missing; restore the services folder.')
    defaults=json.loads(defaults_path.read_text(encoding='utf-8-sig'))
    portable_paths=dict(bridge_python='.tools/portable-env/Scripts/python.exe')
    if existing.get('tts_provider',defaults.get('tts_provider','higgs'))=='higgs':
        portable_paths.update(higgs_python='.tools/portable-env/Scripts/python.exe',higgs_reference='voices/reference.wav')
    defaults.update(portable_paths)
    # Older/source configurations may lack speech or portable-runtime settings.
    # Fill missing fields while retaining explicit provider/voice/user choices.
    config={**defaults,**existing}
    # v0.6: Montenegrin speech recognition uses Bosnian. Older installs copied the
    # template's Serbian default into their own config, so migrate that value.
    if config.get('conversation_language')=='cnr' and config.get('stt_language')=='sr':config['stt_language']='bs'
    # Sentence-by-sentence speech made the pitch jump. The fast profile no longer uses it.
    if profile=='rtx4090-fast' and 'higgs_continuous_streaming' not in existing:config['higgs_sentence_streaming']=False
    for key,value in portable_paths.items():
        if config[key] is None or (isinstance(config[key],str) and not config[key].strip()):config[key]=value
        if not isinstance(config[key],str):raise RuntimeError(f'{key} in services/config.local.json must be a file path.')
    if config.get('tts_provider','higgs')=='higgs':
        reference=ROOT/config['higgs_reference']
        if not reference.is_file() or not reference.with_suffix('.json').is_file():
            raise RuntimeError('Voice reference missing. Place reference.wav and reference.json in voices/ (see START HERE.md).')
        transcript=json.loads(reference.with_suffix('.json').read_text(encoding='utf-8-sig')).get('text')
        if not isinstance(transcript,str) or not transcript.strip():raise RuntimeError('Voice transcript is empty.')
    if preset is not None:
        config['hardware_preset']=preset
        config['dialogue_model']='' # Explicit legacy hardware preset selects its own quant.
    if model is not None:config['dialogue_model']=model
    if config.get('hardware_preset'):
        gpu_name,total_bytes=gpu_properties()
        resolved=resolve_preset(config['hardware_preset'],total_bytes)
        config.update(HARDWARE_PRESETS[resolved])
        config['hardware_preset_resolved']=resolved
        print(f"GPU: {gpu_name} ({total_bytes/1024**3:.1f} GiB); preset: {config['hardware_preset']} -> {resolved}; dialogue GPU layers: {config['llm_gpu_layers']}",flush=True)
    if config.get('dialogue_model'):
        catalog=json.loads((ROOT/'services/dialogue-models.json').read_text(encoding='utf-8'))['models']
        choice=next((m for m in catalog if m['id']==config['dialogue_model']),None)
        if choice is None:raise RuntimeError('Unknown dialogue_model in configuration.')
        config['llm_model_path']=choice['model_path']
        # A hardware preset's layer count belongs to that preset's own, larger model.
        # Keeping it here once ran Gemma with 32 of its layers on the GPU: 15 s per reply instead of 3 s.
        if model is not None or config.get('hardware_preset') or 'llm_gpu_layers' not in config:
            config['llm_gpu_layers']=choice['gpu_layers']
        print(f"Dialogue selection: {choice['label']} ({config['llm_gpu_layers']} GPU layers); speech precision unchanged.",flush=True)
    if original is None or config!=existing:
        if original is not None:
            backup=ROOT/'services/.runtime/config-backups'/f'config-{time.time_ns()}.json'
            backup.parent.mkdir(parents=True,exist_ok=True)
            backup.write_bytes(original)
            print('Updated setup settings; previous configuration saved to '+str(backup),flush=True)
        temporary=config_path.with_suffix('.json.tmp')
        temporary.write_text(json.dumps(config,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
        temporary.replace(config_path)
    return config


def doctor(check_runtime=True,check_model_files=True):
    import torch
    config=json.loads((ROOT/'services/config.local.json').read_text(encoding='utf-8-sig'))
    speech=config.get('tts_provider','higgs')
    if config.get('stt_provider')=='faster-whisper':
        import faster_whisper
    if not torch.cuda.is_available():raise RuntimeError('An NVIDIA GPU and current NVIDIA driver are required.')
    properties=torch.cuda.get_device_properties(0)
    if speech=='higgs':
        import torchaudio
        import transformers
        import soundfile
        if soundfile.info(ROOT/config['higgs_reference']).duration<3:raise RuntimeError('Voice reference is too short.')
        precision=config.get('higgs_quantization','bf16')
        if precision=='bf16' and not torch.cuda.is_bf16_supported():raise RuntimeError('This GPU does not support the selected BF16 voice.')
        if precision in ('int8','nf4'):
            import bitsandbytes
        if properties.total_memory<23*1024**3:raise RuntimeError('The cloned-voice profile requires an NVIDIA GPU with at least 24 GB VRAM.')
        speech+=' '+precision
    print(f'GPU: {properties.name}, {properties.total_memory/1024**3:.1f} GB; speech: {speech}',flush=True)
    if not (ROOT/'unity/Builds/Windows/AlexPrototype.exe').is_file():
        raise RuntimeError('Built game missing. Download the Windows release ZIP, not GitHub Source code.zip.')
    if check_runtime:
        catalog=json.loads((ROOT/'services/dialogue-models.json').read_text(encoding='utf-8'))['models']
        selected=next((m for m in catalog if m['id']==config.get('dialogue_model')),None)
        server=selected['server_path'] if selected else '.tools/llama/llama-server.exe'
        subprocess.run([str(ROOT/server),'--version'],check=True,timeout=30,
                       stdout=subprocess.DEVNULL,creationflags=getattr(subprocess,'CREATE_NO_WINDOW',0))


def main():
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--check',action='store_true')
    parser.add_argument('--preset',choices=['auto',*HARDWARE_PRESETS])
    parser.add_argument('--model',choices=['bonsai','gemma','gemma-q8','qwen','qwen7b','qwen9b'],help='Install/select an in-game dialogue model; keeps speech precision unchanged')
    parser.add_argument('--configure-only',action='store_true',help='Resolve GPU settings without downloading or starting services')
    parser.add_argument('--verify-files',action='store_true',help='Check model hashes without loading libraries')
    args=parser.parse_args();manifest=json.loads((ROOT/'services/portable-manifest.json').read_text(encoding='utf-8'))
    try:config=configure(args.preset,args.model)
    except ModuleNotFoundError as error:
        if not args.check:raise
        raise MissingPythonDependencies('Python dependency is missing: '+str(error)) from error
    manifest=selected_manifest(manifest,config)
    if args.configure_only:return
    if args.verify_files:validate_files(manifest,True);print('MODEL_CHECKSUMS_OK');return
    if not args.check:
        doctor(False,False)
        missing_bytes=sum(entry['bytes'] for model in manifest['models'] for entry in model['files']
                          if not contained(ROOT,model['destination']+'/'+entry['name']).is_file())
        if shutil.disk_usage(ROOT).free<missing_bytes+2*1024**3:
            raise RuntimeError('Not enough free disk space for the selected profile downloads; allow the missing models plus 2 GB.')
        hf=Path(sys.executable).with_name('hf.exe')
        for model in manifest['models']:
            print('Preparing '+model['repo'],flush=True)
            # Pinned revisions and an explicit file list avoid unrelated quantizations.
            missing=[];damaged=[]
            for entry in model['files']:
                path=contained(ROOT,model['destination']+'/'+entry['name'])
                if not path.exists():missing.append(entry['name'])
                elif path.stat().st_size!=entry['bytes'] or digest(path)!=entry['sha256']:damaged.append(entry['name'])
            direct=[entry for entry in model['files'] if entry.get('url') and entry['name'] in missing+damaged]
            for entry in direct:
                path=contained(ROOT,model['destination']+'/'+entry['name']);path.parent.mkdir(parents=True,exist_ok=True)
                temporary=path.with_suffix('.download');urllib.request.urlretrieve(entry['url'],temporary)
                if temporary.stat().st_size!=entry['bytes'] or digest(temporary)!=entry['sha256']:
                    raise RuntimeError('Model checksum mismatch: '+entry['name'])
                temporary.replace(path)
            direct_names={entry['name'] for entry in direct}
            missing=[name for name in missing if name not in direct_names]
            damaged=[name for name in damaged if name not in direct_names]
            for names,force in [(missing,False),(damaged,True)]:
                if names:
                    subprocess.run([str(hf),'download',model['repo'],*names,'--revision',model['revision'],
                        '--local-dir',str(contained(ROOT,model['destination'])),*(['--force-download'] if force else [])],check=True)
        for entry in manifest['runtimes']:download_runtime(entry)
        validate_files(manifest,True)
    else:
        # Configuration and hardware errors are fatal; missing managed packages
        # and model files have distinct exit codes for launcher recovery.
        try:doctor(False,False)
        except ModuleNotFoundError as error:
            raise MissingPythonDependencies('Python dependency is missing: '+str(error)) from error
        validate_files(manifest)
    doctor()
    print('PORTABLE_READY',flush=True)


if __name__=='__main__':
    try:main()
    except MissingInstallFiles as error:
        print(error, file=sys.stderr, flush=True)
        sys.exit(2)
    except MissingPythonDependencies as error:
        print(error, file=sys.stderr, flush=True)
        sys.exit(3)
