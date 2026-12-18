"""TAMU app selection, local auxiliary jobs and credential boundaries. No live services."""

import asyncio
import json
import os
import ssl
from contextlib import contextmanager
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import AsyncMock

import pytest

from freefall import cli, first_model
from freefall.config import Config, ConfigError, load_config
from freefall.providers import _http, get_provider
from freefall.server.dispatch import MissingKey
from freefall.server.session import LiveStartError, Session

GEMMA = "tamu:google/gemma-4-31B-it"
ORNITH = "tamu:ornith-ai/Ornith-1.5-397B"


@contextmanager
def _session(cfg, ws=None):
    session = Session(cfg, ws=ws)
    try:
        yield session
    finally:
        asyncio.run(session.close())


def test_windows_gateway_tls_is_verified_and_scoped(monkeypatch):
    monkeypatch.setattr(_http, "sys", SimpleNamespace(platform="win32"))
    context = _http._tls_verification("https://gateway.api.tamu.ai/v1")
    assert isinstance(context, ssl.SSLContext) and context.check_hostname
    assert context.verify_mode == ssl.CERT_REQUIRED
    assert _http._tls_verification("https://gateway.api.tamu.ai.invalid/v1") is True
    monkeypatch.setattr(_http, "sys", SimpleNamespace(platform="darwin"))
    assert _http._tls_verification("https://gateway.api.tamu.ai/v1") is True


@pytest.mark.parametrize("selected", [GEMMA, ORNITH])
def test_windows_portable_config(selected, monkeypatch):
    path = Path(__file__).resolve().parents[1] / "clients/windows/packaging/tamu.toml"
    for name in list(os.environ):
        if name.startswith("FREEFALL_"):
            monkeypatch.delenv(name)
    assert load_config(path).provider == GEMMA
    cfg = load_config(path, app_provider=selected)
    assert (cfg.provider, cfg.decider, cfg.stt, cfg.pointer) == (selected, "local", "off", "off")
    assert cfg.confirmations and not cfg.app_notes and not cfg.log_sessions
    assert cfg.max_tokens == (2048 if selected == ORNITH else 600)


@pytest.fixture
def config_path(tmp_path, monkeypatch):
    path = tmp_path / "config.toml"
    path.write_text("")
    for name in ("TAMU_API_KEY", "FREEFALL_TAMU_BASE_URL", "FREEFALL_PROVIDER", "FREEFALL_STT"):
        monkeypatch.delenv(name, raising=False)
    return path


def test_ornith_budget_follows_the_selected_planner(config_path, monkeypatch):
    monkeypatch.delenv("FREEFALL_MAX_TOKENS", raising=False)
    config_path.write_text(f'provider = "{ORNITH}"\n')
    assert load_config(config_path).max_tokens == 2048
    assert load_config(config_path, app_provider=GEMMA).max_tokens == 600
    assert load_config(config_path, {"provider": "ollama:vision"}).max_tokens == 600


def test_ornith_preserves_explicit_token_limits(config_path, monkeypatch):
    monkeypatch.delenv("FREEFALL_MAX_TOKENS", raising=False)
    config_path.write_text("max_tokens = 600\n")
    assert load_config(config_path, app_provider=ORNITH).max_tokens == 600
    monkeypatch.setenv("FREEFALL_MAX_TOKENS", "1024")
    assert load_config(config_path, app_provider=ORNITH).max_tokens == 1024
    assert load_config(config_path, {"max_tokens": 4096}, app_provider=ORNITH).max_tokens == 4096


@pytest.mark.parametrize("selected,stale", [(GEMMA, ORNITH), (ORNITH, GEMMA), (ORNITH, "chatgpt:default")])
def test_app_model_and_recipients(config_path, monkeypatch, selected, stale):
    config_path.write_text(
        f'provider = "{stale}"\ndecider = "openai:old"\nstt = "gemini:old"\ncoordinate_space = "pixels"'
    )
    monkeypatch.setenv("FREEFALL_PROVIDER", stale)
    monkeypatch.setenv("OPENAI_API_KEY", "other-fixture")
    monkeypatch.setenv("TAMU_API_KEY", "tamu-fixture")
    args = cli.build_parser().parse_args(["serve", "--config", str(config_path), "--app-provider", selected])
    cfg = cli._config_from_args(args)
    assert cfg.provider_note and cfg.coordinate_space == "norm1000"
    assert cli._ping_specs(cfg) == [selected]
    assert any("TAMU_API_KEY" in note for note in cli.serve_notes(cfg))
    ws = AsyncMock()

    with _session(cfg, ws) as session:
        asyncio.run(session.create({"mode": "dry-run", "modes": ["dry-run"]}))
    events = [json.loads(call.args[0]) for call in ws.send.await_args_list]
    details = next(event["data"] for event in events if event["type"] == "session.created")
    assert details["provider"] == get_provider(selected, cfg).name == selected
    assert details["decider"] == "local"
    assert details["stt"] == "whisper:turbo" and details["voice_local"] is True
    assert "tamu-fixture" not in json.dumps(events)


def test_tamu_defaults_and_other_providers(config_path):
    assert first_model.default_model("tamu") == "google/gemma-4-31B-it"
    for cfg in (Config(provider="tamu:"), load_config(config_path, {"provider": "tamu"})):
        assert (cfg.provider, cfg.decider, cfg.stt) == (GEMMA, "local", "whisper:turbo")
    cfg = load_config(config_path, {"provider": "openai:other", "decider": "openai:decider", "stt": "openai:stt"})
    assert (cfg.provider, cfg.decider, cfg.stt) == ("openai:other", "openai:decider", "openai:stt")


@pytest.mark.parametrize("local", ["off", "whisper:small", "whisper-local", "parakeet:v3"])
def test_explicit_local_speech(config_path, local):
    assert load_config(config_path, {"stt": local}, app_provider=GEMMA).stt == local


def test_missing_key_and_health_report(config_path, monkeypatch):
    monkeypatch.setenv("FREEFALL_APP_KEYS", "")
    monkeypatch.setenv("OPENAI_API_KEY", "other-fixture")
    cfg = load_config(config_path, app_provider=GEMMA)
    assert not cli._ping_specs(cfg)
    with _session(cfg) as session:
        with pytest.raises(MissingKey, match="No key for TAMU Gateway"):
            session.require_key(GEMMA)
    report = cli.selected_key_report(cfg, "TAMU Gateway", False)
    assert all("TAMU_API_KEY" in line and "FAIL" in line for line in report)
    assert any("TAMU_API_KEY" in line for line in cli.doctor_fixes([], set(), set(), cfg))


def test_conflicting_app_and_command_line_choices(config_path):
    with pytest.raises(ConfigError, match="Conflicting"):
        load_config(config_path, {"provider": ORNITH}, app_provider=GEMMA)


def test_unknown_model_is_never_substituted(config_path):
    with pytest.raises(ConfigError, match="Unknown TAMU"):
        load_config(config_path, app_provider=GEMMA.lower())
    with pytest.raises(ConfigError, match="Unknown TAMU"):
        get_provider("tamu:other-model", Config())


@pytest.mark.parametrize("url", ["http://localhost/v1", "https://gateway.api.tamu.ai.invalid/v1", "https://x.invalid"])
def test_endpoint_is_fixed(config_path, monkeypatch, url):
    config_path.write_text(f'[base_urls]\ntamu = "{url}"')
    with pytest.raises(ConfigError, match="fixed"):
        load_config(config_path, app_provider=ORNITH)
    monkeypatch.setenv("FREEFALL_TAMU_BASE_URL", url)
    with pytest.raises(ConfigError, match="fixed"):
        get_provider(GEMMA, Config())


@pytest.mark.parametrize(
    "vendor,name", [("tamu", "OPENAI_API_KEY"), ("ollama", "TAMU_API_KEY"), ("openai", "tamu_api_key")]
)
def test_key_aliases_are_refused_in_both_directions(config_path, vendor, name):
    config_path.write_text(f'[keys]\n{vendor} = "{name}"')
    with pytest.raises(ConfigError, match="TAMU_API_KEY"):
        load_config(config_path)
    config_path.write_text(f'[key_envs]\n{vendor} = ["{name}"]')
    with pytest.raises(ConfigError, match="TAMU_API_KEY"):
        load_config(config_path)
    with pytest.raises(ConfigError, match="TAMU_API_KEY"):
        Config(key_envs={vendor: [name]}).api_key(vendor)
    with pytest.raises(ConfigError, match="TAMU_API_KEY"):
        cli._apply_key_envs(Config(), [f"{vendor}={name}"])


def test_tamu_disables_external_pointer_and_live_even_when_speech_is_off(config_path):
    cfg = load_config(config_path, {"stt": "off", "pointer": "dexter:wss://other.invalid"}, app_provider=GEMMA)
    assert not cfg.pointer
    assert any("external pointer" in note for note in cfg.kept_local)
    assert cli.pointer_check(cfg)[0].startswith("off")
    assert "whisper:turbo" in cli.voice_check(cfg)[0]

    with _session(cfg, AsyncMock()) as session:
        with pytest.raises(LiveStartError, match="TAMU Gateway"):
            asyncio.run(session.live_start())
        assert session.live is None
