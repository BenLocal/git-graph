# Agent instruction docs (AGENTS.md and docs/), maintained with the agents-dot-md skill.

AGENTS_SKILL ?= $(HOME)/.claude/skills/agents-dot-md

.PHONY: reindex

reindex: ## Rebuild agent indexes when configured
	@if grep -Eq '^<!-- (SKILLS|MODULES|MEMORY):START -->$$' AGENTS.md; then \
		$(PYTHON) "$(AGENTS_SKILL)/scripts/reindex.py" .; \
	else \
		printf '%s\n' 'No generated agent indexes are configured.'; \
	fi
