using FluentValidation;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Gregbev.Application.Common.Behaviours;

public class ValidationBehaviour<TReq, TRes> : IPipelineBehavior<TReq, TRes>
    where TReq : notnull
{
    private readonly IEnumerable<IValidator<TReq>> _validators;
    public ValidationBehaviour(IEnumerable<IValidator<TReq>> validators) => _validators = validators;

    public async Task<TRes> Handle(TReq request, RequestHandlerDelegate<TRes> next, CancellationToken ct)
    {
        if (!_validators.Any()) return await next();
        var ctx      = new ValidationContext<TReq>(request);
        var failures = _validators.Select(v => v.Validate(ctx))
                                  .SelectMany(r => r.Errors)
                                  .Where(f => f != null)
                                  .ToList();
        if (failures.Any()) throw new ValidationException(failures);
        return await next();
    }
}

public class LoggingBehaviour<TReq, TRes> : IPipelineBehavior<TReq, TRes>
    where TReq : notnull
{
    private readonly ILogger<LoggingBehaviour<TReq, TRes>> _log;
    public LoggingBehaviour(ILogger<LoggingBehaviour<TReq, TRes>> log) => _log = log;

    public async Task<TRes> Handle(TReq request, RequestHandlerDelegate<TRes> next, CancellationToken ct)
    {
        _log.LogDebug("→ {Request}", typeof(TReq).Name);
        var result = await next();
        _log.LogDebug("← {Request}", typeof(TReq).Name);
        return result;
    }
}
